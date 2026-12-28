using System.IO;
using System.Text.Json;
using Redline.Hardware;

namespace Redline;

// Saved as numbers. 1 was a Quiet mode, removed because the AN515-45 spins faster at 20% than on Auto.
public enum FanChoice { Auto = 0, Balanced = 2, Cool = 3, Custom = 4, Fixed = 5, Max = 6 }

/// <summary>What the user picked, kept in %APPDATA%\Redline\settings.json.</summary>
public sealed class UserSettings
{
    static readonly string File = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Redline", "settings.json");

    public FanChoice Fan { get; set; } = FanChoice.Auto;
    public OriginalPower? OriginalPower { get; set; }
    public List<GameProfile> Games { get; set; } = [];
    public BeforeGame? BeforeGame { get; set; }
    public bool NitroKey { get; set; } = true;
    public bool BrightnessKeys { get; set; } = true;
    public bool BrightnessOverlay { get; set; } = true;
    public bool KeepInTray { get; set; } = true;
    public bool TrayExplained { get; set; }
    public double CpuFixed { get; set; } = 60;
    public double GpuFixed { get; set; } = 60;
    public CurvePoint[] CpuCurve { get; set; } = FanSettings.Balanced;
    public CurvePoint[] GpuCurve { get; set; } = FanSettings.Balanced;

    /// <param name="instead">A game's fan mode, used in place of the user's own choice.</param>
    public FanSettings ToFanSettings(FanChoice? instead = null)
    {
        var fan = instead ?? Fan;
        var (cpu, gpu) = fan switch
        {
            FanChoice.Balanced => (FanSettings.Balanced, FanSettings.Balanced),
            FanChoice.Cool => (FanSettings.Cool, FanSettings.Cool),
            _ => (CpuCurve, GpuCurve)
        };
        var mode = fan switch { FanChoice.Auto => FanMode.Auto, FanChoice.Max => FanMode.Max, FanChoice.Fixed => FanMode.Fixed, _ => FanMode.Curve };
        return new FanSettings { Mode = mode, CpuFixed = CpuFixed, GpuFixed = GpuFixed, CpuCurve = cpu, GpuCurve = gpu }.Clean();
    }

    public static UserSettings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<UserSettings>(System.IO.File.ReadAllText(File)) ?? new();
            if (!Enum.IsDefined(s.Fan)) s.Fan = FanChoice.Auto;
            s.Games = [.. (s.Games ?? []).Where(g => !string.IsNullOrWhiteSpace(g?.Exe))];
            var clean = new FanSettings { CpuCurve = s.CpuCurve, GpuCurve = s.GpuCurve, CpuFixed = s.CpuFixed, GpuFixed = s.GpuFixed }.Clean();
            (s.CpuCurve, s.GpuCurve, s.CpuFixed, s.GpuFixed) = (clean.CpuCurve, clean.GpuCurve, clean.CpuFixed, clean.GpuFixed);
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File + ".new", JsonSerializer.Serialize(this));
            System.IO.File.Move(File + ".new", File, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the choice still applies until the app closes */ }
    }
}
