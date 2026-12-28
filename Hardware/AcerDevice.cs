using System.Management;

namespace Redline.Hardware;

public sealed record KeyboardSettings
{
    public int Effect { get; init; } = 3;
    public int Speed { get; init; } = 5;          // 1-9
    public int Brightness { get; init; } = 100;   // 0-100, 0 is off
    public bool Left { get; init; }
    public byte R { get; init; } = 255;
    public byte G { get; init; }
    public byte B { get; init; }

    public KeyboardSettings Clean() => this with { Effect = Math.Clamp(Effect, 0, 5), Speed = Math.Clamp(Speed, 1, 9), Brightness = Math.Clamp(Brightness, 0, 100) };
}

/// <summary>Acer's own control interface. Needs administrator rights. Payload formats as documented by NitroRust for the AN515-45.</summary>
sealed class AcerDevice : IDisposable
{
    const uint CpuTemp = 0x0101, CpuRpm = 0x0201, GpuRpm = 0x0601, GpuTemp = 0x0A01;
    const ulong AutoBoth = 0x41_0009, MaxBoth = 0x82_0009, CustomBoth = 0xC3_0009, CpuFan = 1, GpuFan = 4;
    readonly ManagementObject _acer;

    AcerDevice(ManagementObject acer) => _acer = acer;

    public static AcerDevice? Open()
    {
        using var type = new ManagementClass(@"root\WMI", "AcerGamingFunction", null);
        return type.GetInstances().Cast<ManagementObject>().FirstOrDefault() is { } acer ? new(acer) : null;
    }

    public (double? CpuTemp, double? CpuRpm, double? GpuTemp, double? GpuRpm) ReadSensors() =>
        (Sensor(CpuTemp, 0xFF), Sensor(CpuRpm, 0xFFFF), Sensor(GpuTemp, 0xFF), Sensor(GpuRpm, 0xFFFF));

    double? Sensor(uint address, uint mask)
    {
        ulong raw = Call("GetGamingSysInfo", address);
        return (raw & 0xFF) == 0 ? (raw >> 8) & mask : null;   // low byte is a status, 0 = OK
    }

    public ulong ReadFanBehavior() => Call("GetGamingFanBehavior", 9u);

    /// <returns>False if the firmware refused.</returns>
    public bool SetFans(FanTarget target)
    {
        if (target.Mode == FanMode.Auto) return Call("SetGamingFanBehavior", AutoBoth) == 0;
        if (target.Mode == FanMode.Max) return Call("SetGamingFanBehavior", MaxBoth) == 0;
        // The mode has to be set before the speeds, or the firmware may ignore them.
        bool ok = Call("SetGamingFanBehavior", CustomBoth) == 0 && SetSpeed(CpuFan, target.Cpu) && SetSpeed(GpuFan, target.Gpu);
        if (!ok) Call("SetGamingFanBehavior", AutoBoth);   // never stay in custom mode at an unknown speed
        return ok;
    }

    bool SetSpeed(ulong fan, int percent) =>
        Call("SetGamingFanSpeed", fan | (ulong)Math.Clamp(percent, FanSettings.MinSpeed, 100) << 8) == 0;

    public bool SetKeyboard(KeyboardSettings k)
    {
        var data = new byte[16];
        data[0] = (byte)k.Effect;
        data[1] = (byte)(k.Effect == 0 ? 0 : k.Speed);
        data[2] = (byte)k.Brightness;
        data[4] = (byte)(k.Left ? 2 : 1);
        (data[5], data[6], data[7], data[8], data[9]) = (k.R, k.G, k.B, 3, 1);
        bool ok = Call("SetGamingKBBacklight", data) == 0;
        if (k.Effect == 0 && k.Brightness > 0)   // a still colour is set separately for each of the four zones
            for (int zone = 0; zone < 4; zone++)
                ok &= Call("SetGamingRgbKb", 1u << zone | (uint)k.R << 8 | (uint)k.G << 16 | (uint)k.B << 24) == 0;
        return ok;
    }

    public KeyboardSettings? ReadKeyboard()
    {
        using var output = _acer.InvokeMethod("GetGamingKBBacklight", null, null);
        if (output?["gmOutput"] is not byte[] { Length: >= 8 } d || Convert.ToInt32(output["gmReturn"]) != 0) return null;
        return new KeyboardSettings { Effect = d[0], Speed = d[1], Brightness = d[2], Left = d[4] == 2, R = d[5], G = d[6], B = d[7] }.Clean();
    }

    ulong Call(string method, object value)
    {
        using var input = _acer.GetMethodParameters(method);
        input["gmInput"] = value;
        using var output = _acer.InvokeMethod(method, input, null);
        return Convert.ToUInt64(output["gmOutput"] ?? throw new InvalidOperationException($"{method} gave no answer."));
    }

    public void Dispose() => _acer.Dispose();
}
