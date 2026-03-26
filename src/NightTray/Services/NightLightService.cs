// Night Light toggle logic ported from TinyScreen by Maclay74 (Mikhail Kozlov).
// Original: https://github.com/Maclay74/tiny-screen/blob/main/TinyScreen/Src/Services/NightLight.cs
//
// MIT License
// 
// Copyright (c) 2022 MIkhail Kozlov
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System;
using System.Timers;
using Microsoft.Win32;

namespace NightTray.Services;

public sealed class NightLightService : IDisposable
{
    private const string StatePath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    private const string SettingsPath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.settings\windows.data.bluelightreduction.settings";

    // Night light color temperature range in Kelvin
    private const int MinTemp = 1200; // warmest (max intensity)
    private const int MaxTemp = 6500; // coolest (min intensity)

    // Bond CompactBinary v1 field tag for field 40, BT_INT16: (0xC0 | 15), varint(40)
    private const byte SettingsTempTag0 = 0xCF;
    private const byte SettingsTempTag1 = 0x28;

    private readonly Timer _pollTimer;
    private bool _lastKnownEnabled;
    private int _lastKnownIntensity;

    // Events fire on a background thread — subscribers must marshal to UI thread.
    public event Action<bool>? EnabledChanged;
    public event Action<int>? IntensityChanged;

    public bool IsSupported { get; }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(StatePath);
            if (key == null) return false;
            var data = key.GetValue("Data") as byte[];
            if (data == null || data.Length < 19) return false;
            return data[18] == 0x15;
        }
    }

    /// <summary>
    /// Night light intensity as 0-100 percentage. 0 = coolest, 100 = warmest.
    /// </summary>
    public int Intensity
    {
        get => ReadIntensityFromRegistry();
        set => WriteIntensityToRegistry(value);
    }

    public NightLightService()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StatePath);
        IsSupported = key != null;

        if (IsSupported)
        {
            _lastKnownEnabled = IsEnabled;
            _lastKnownIntensity = Intensity;
        }

        _pollTimer = new Timer(1500);
        _pollTimer.Elapsed += PollRegistryState;
        _pollTimer.AutoReset = true;
    }

    public void StartWatching() => _pollTimer.Start();
    public void StopWatching() => _pollTimer.Stop();

    public void SetEnabled(bool enabled)
    {
        if (!IsSupported || IsEnabled == enabled) return;

        using var key = Registry.CurrentUser.OpenSubKey(StatePath, true);
        if (key == null) return;
        var data = key.GetValue("Data") as byte[];
        if (data == null || data.Length < 25) return;

        byte[] newData;

        if (enabled)
        {
            // Insert field 0 (BT_INT32 tag 0x10, value 0x00) into inner payload at position 23
            newData = new byte[data.Length + 2];
            Array.Copy(data, 0, newData, 0, 22);
            Array.Copy(data, 23, newData, 25, data.Length - 23);
            newData[18] = (byte)(data[18] + 2);
            newData[23] = 0x10;
            newData[24] = 0x00;
        }
        else
        {
            // Remove field 0 (2 bytes) from inner payload
            newData = new byte[data.Length - 2];
            Array.Copy(data, 0, newData, 0, 22);
            Array.Copy(data, 25, newData, 23, data.Length - 25);
            newData[18] = (byte)(data[18] - 2);
        }

        IncrementBlobCounter(newData);
        key.SetValue("Data", newData, RegistryValueKind.Binary);
        key.Flush();
    }

    /// <summary>
    /// Reads color temperature from the settings registry blob (Bond CompactBinary v1)
    /// and converts to 0-100 intensity percentage.
    /// </summary>
    private int ReadIntensityFromRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsPath);
        if (key == null) return 50;
        var data = key.GetValue("Data") as byte[];
        if (data == null) return 50;

        int idx = FindTemperatureField(data);
        if (idx < 0) return 50;

        int zigzag = DecodeVarint(data, idx + 2);
        int temperature = ZigZagDecode(zigzag);
        return TemperatureToIntensity(Math.Clamp(temperature, MinTemp, MaxTemp));
    }

    /// <summary>
    /// Converts 0-100 intensity to color temperature in Kelvin and writes it
    /// into the settings registry blob in-place.
    /// </summary>
    private void WriteIntensityToRegistry(int intensity)
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsPath, true);
        if (key == null) return;
        var data = key.GetValue("Data") as byte[];
        if (data == null) return;

        int idx = FindTemperatureField(data);
        if (idx < 0) return;

        int temperature = IntensityToTemperature(intensity);
        int zigzag = ZigZagEncode(temperature);

        // Temperatures 1200-6500 always encode as a 2-byte varint (values 2400-13000)
        data[idx + 2] = (byte)((zigzag & 0x7F) | 0x80);
        data[idx + 3] = (byte)((zigzag >> 7) & 0x7F);

        IncrementBlobCounter(data);
        key.SetValue("Data", data, RegistryValueKind.Binary);
        key.Flush();
    }

    /// <summary>
    /// Finds the byte offset of the temperature field tag (0xCF 0x28) in the blob.
    /// Returns -1 if not found.
    /// </summary>
    private static int FindTemperatureField(byte[] data)
    {
        for (int i = 0; i < data.Length - 3; i++)
        {
            if (data[i] == SettingsTempTag0 && data[i + 1] == SettingsTempTag1)
                return i;
        }
        return -1;
    }

    private static int DecodeVarint(byte[] data, int offset)
    {
        int result = 0;
        int shift = 0;
        while (offset < data.Length)
        {
            byte b = data[offset++];
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        return result;
    }

    private static int ZigZagDecode(int value) => (int)((uint)value >> 1) ^ -(value & 1);
    private static int ZigZagEncode(int value) => (value << 1) ^ (value >> 31);

    /// <summary>
    /// Increments the outer CloudStore wrapper timestamp varint (bytes 10-14)
    /// to signal that the blob has been modified.
    /// </summary>
    private static void IncrementBlobCounter(byte[] data)
    {
        for (int i = 10; i < 15 && i < data.Length; i++)
        {
            if (data[i] != 0xFF)
            {
                data[i]++;
                break;
            }
        }
    }

    /// <summary>
    /// 0% intensity = 6500K (coolest), 100% intensity = 1200K (warmest).
    /// </summary>
    private static int IntensityToTemperature(int intensity)
    {
        intensity = Math.Clamp(intensity, 0, 100);
        return MaxTemp - (int)((intensity / 100.0) * (MaxTemp - MinTemp));
    }

    private static int TemperatureToIntensity(int temperature)
    {
        temperature = Math.Clamp(temperature, MinTemp, MaxTemp);
        return (int)(((MaxTemp - temperature) / (double)(MaxTemp - MinTemp)) * 100);
    }

    private void PollRegistryState(object? sender, ElapsedEventArgs e)
    {
        try
        {
            bool currentEnabled = IsEnabled;
            int currentIntensity = Intensity;

            if (currentEnabled != _lastKnownEnabled)
            {
                _lastKnownEnabled = currentEnabled;
                EnabledChanged?.Invoke(currentEnabled);
            }

            if (currentIntensity != _lastKnownIntensity)
            {
                _lastKnownIntensity = currentIntensity;
                IntensityChanged?.Invoke(currentIntensity);
            }
        }
        catch
        {
            // Ignore transient registry read errors during polling
        }
    }

    public void Dispose()
    {
        _pollTimer.Stop();
        _pollTimer.Dispose();
    }

}
