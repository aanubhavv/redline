using Redline.Hardware;

int failed = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}"); if (!ok) failed++; }
CurvePoint[] points = [new(40, 20), new(60, 25), new(70, 35), new(80, 55), new(88, 85)];
FanSettings curve = new() { Mode = FanMode.Curve, CpuCurve = points, GpuCurve = points };
FanSettings slow = new() { Mode = FanMode.Fixed, CpuFixed = 20, GpuFixed = 20 };

Check("Auto is passed to the laptop", new FanController().Decide(new(), 95, 95) == new FanTarget(FanMode.Auto));
Check("Max is passed to the laptop", new FanController().Decide(new() { Mode = FanMode.Max }, null, null).Mode == FanMode.Max);
Check("Slow fixed speed is overridden at 90 on the CPU", new FanController().Decide(slow, 90, 50) is { Cpu: 100, Gpu: 100, Protecting: true });
Check("Slow fixed speed is overridden at 90 on the GPU", new FanController().Decide(slow, 50, 90) is { Cpu: 100, Gpu: 100, Protecting: true });
Check("A curve is overridden at 90 on the first reading", new FanController().Decide(curve, 91, null) is { Cpu: 100, Protecting: true });

var c = new FanController();
c.Decide(slow, 91, 50);
Check("Protection holds at 87", c.Decide(slow, 87, 50).Protecting);
Check("Protection holds if the sensor blips", c.Decide(slow, null, 50) is { Cpu: 100, Protecting: true });
Check("Protection ends at 84", c.Decide(slow, 84, 50) is { Cpu: 20, Protecting: false });

c = new();
Check("No sensor at start means Auto", c.Decide(slow, null, null) is { Mode: FanMode.Auto, SensorLost: true });
c.Decide(slow, 60, 50); c.Decide(slow, null, 50);
Check("Two missed readings are tolerated", c.Decide(slow, null, 50).Mode == FanMode.Fixed);
Check("Three missed readings mean Auto", c.Decide(slow, null, 50) is { Mode: FanMode.Auto, SensorLost: true });
Check("Zero degrees counts as missing", new FanController().Decide(slow, 0, 0).SensorLost);

c = new();
Check("Curve midpoint is interpolated", c.Decide(curve, 65, 65) is { Cpu: 30, Gpu: 30 });
Check("A sleeping GPU follows the CPU", new FanController().Decide(curve, 80, 0) is { Cpu: 55, Gpu: 55 });
c = new(); c.Decide(curve, 80, 80);
int last = 55, worst = 0;
for (int i = 0; i < 40; i++) { int now = c.Decide(curve, 50, 50).Cpu; worst = Math.Max(worst, last - now); last = now; }
Check($"Slows gently (max {worst}% a second) and settles at {last}%", worst <= 2 && last is >= 22 and <= 26);

var bad = new FanSettings { Mode = (FanMode)99, CpuFixed = -5, GpuFixed = double.NaN, CpuCurve = null!, GpuCurve = [new(80, 90), new(40, 0), new(60, 95), new(500, 10), new(-9, 30)] }.Clean();
Check("Bad input is made safe", bad is { Mode: FanMode.Auto, CpuFixed: 20, GpuFixed: 100 } && bad.CpuCurve.Length == 5);
Check("Curves never slow down as it gets hotter", bad.GpuCurve.Zip(bad.GpuCurve.Skip(1)).All(p => p.First.Temp <= p.Second.Temp && p.First.Speed <= p.Second.Speed));
Console.WriteLine(failed == 0 ? "All passed" : $"{failed} failed");
return failed;
