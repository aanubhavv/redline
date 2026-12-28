namespace Redline.Hardware;

public enum FanMode { Auto, Max, Fixed, Curve }

public sealed record CurvePoint(double Temp, double Speed);

public sealed record FanSettings
{
    public const int MinSpeed = 20, PointCount = 5;
    public const double MinTemp = 30, MaxTemp = 90;

    public FanMode Mode { get; init; } = FanMode.Auto;
    public double CpuFixed { get; init; } = 60;
    public double GpuFixed { get; init; } = 60;
    public CurvePoint[] CpuCurve { get; init; } = Balanced;
    public CurvePoint[] GpuCurve { get; init; } = Balanced;

    public static CurvePoint[] Balanced => [new(40, 25), new(55, 35), new(65, 45), new(75, 60), new(85, 90)];
    public static CurvePoint[] Cool => [new(40, 40), new(55, 50), new(65, 65), new(75, 85), new(82, 100)];

    /// <summary>Makes any input safe: in range, in order, and never slower when hotter.</summary>
    public FanSettings Clean() => this with
    {
        Mode = Enum.IsDefined(Mode) ? Mode : FanMode.Auto,
        CpuFixed = Speed(CpuFixed), GpuFixed = Speed(GpuFixed),
        CpuCurve = Clean(CpuCurve), GpuCurve = Clean(GpuCurve)
    };

    static double Speed(double v) => double.IsFinite(v) ? Math.Clamp(v, MinSpeed, 100) : 100;

    static CurvePoint[] Clean(CurvePoint[]? curve)
    {
        if (curve is not { Length: PointCount } || curve.Any(p => p is null || !double.IsFinite(p.Temp))) return Balanced;
        var points = curve.Select(p => new CurvePoint(Math.Clamp(p.Temp, MinTemp, MaxTemp), Speed(p.Speed))).OrderBy(p => p.Temp).ToArray();
        for (int i = 1; i < points.Length; i++)
            if (points[i].Speed < points[i - 1].Speed) points[i] = points[i] with { Speed = points[i - 1].Speed };
        return points;
    }

    public static double SpeedAt(CurvePoint[] curve, double temp)
    {
        if (temp <= curve[0].Temp) return curve[0].Speed;
        for (int i = 1; i < curve.Length; i++)
        {
            var (a, b) = (curve[i - 1], curve[i]);
            if (temp > b.Temp) continue;
            return b.Temp == a.Temp ? b.Speed : a.Speed + (b.Speed - a.Speed) * (temp - a.Temp) / (b.Temp - a.Temp);
        }
        return curve[^1].Speed;
    }
}

/// <param name="Mode">Auto, Max or Fixed: what the laptop's firmware is told.</param>
public sealed record FanTarget(FanMode Mode, int Cpu = 0, int Gpu = 0, bool Protecting = false, bool SensorLost = false);

/// <summary>Decides fan speeds once a second. No hardware access, so the safety rules can be tested.</summary>
public sealed class FanController
{
    public const double ProtectAt = 90, ProtectUntil = 84;
    const int MissesAllowed = 3, Smoothing = 4;
    const double FastestDrop = 2, SmallestChange = 3;

    readonly Queue<double> _cpu = new(), _gpu = new();
    double? _cpuSpeed, _gpuSpeed;
    bool _protecting;
    int _misses = MissesAllowed;   // no reading yet counts as no sensor

    public FanTarget Decide(FanSettings s, double? cpuTemp, double? gpuTemp)
    {
        if (cpuTemp is not > 0) cpuTemp = null;
        if (gpuTemp is not > 0) gpuTemp = null;   // reads 0 while the graphics chip sleeps
        _misses = cpuTemp is null ? _misses + 1 : 0;

        if (s.Mode is FanMode.Auto or FanMode.Max)
        {
            (_cpuSpeed, _gpuSpeed, _protecting) = (null, null, false);
            return new(s.Mode);
        }
        // Without a temperature we cannot protect the laptop, so its own control takes over.
        if (_misses >= MissesAllowed || (cpuTemp is null && _cpuSpeed is null))
        {
            (_cpuSpeed, _gpuSpeed) = (null, null);
            return new(FanMode.Auto, SensorLost: true);
        }

        double hottest = Math.Max(cpuTemp ?? 0, gpuTemp ?? 0);
        if (hottest >= ProtectAt) _protecting = true;
        else if (cpuTemp is not null && hottest <= ProtectUntil) _protecting = false;

        double? cpu = Average(_cpu, cpuTemp), gpu = Average(_gpu, gpuTemp);
        if (_protecting) (_cpuSpeed, _gpuSpeed) = (100, 100);
        else if (s.Mode == FanMode.Fixed) (_cpuSpeed, _gpuSpeed) = (s.CpuFixed, s.GpuFixed);
        else if (cpu is { } c)
        {
            _cpuSpeed = Step(_cpuSpeed, FanSettings.SpeedAt(s.CpuCurve, c));
            _gpuSpeed = Step(_gpuSpeed, FanSettings.SpeedAt(s.GpuCurve, gpu ?? c));
        }
        return new(FanMode.Fixed, (int)Math.Round(_cpuSpeed ?? 100), (int)Math.Round(_gpuSpeed ?? 100), _protecting);
    }

    static double? Average(Queue<double> recent, double? value)
    {
        if (value is not { } v) { recent.Clear(); return null; }
        recent.Enqueue(v);
        if (recent.Count > Smoothing) recent.Dequeue();
        return recent.Average();
    }

    /// <summary>Speeds up at once, slows down gently, and ignores tiny changes so the fans don't hunt.</summary>
    static double Step(double? from, double to)
    {
        if (from is not { } f) return to;
        if (Math.Abs(to - f) < SmallestChange) return f;
        return to > f ? to : Math.Max(to, f - FastestDrop);
    }
}
