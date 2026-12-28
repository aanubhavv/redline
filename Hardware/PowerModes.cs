using System.Runtime.InteropServices;
using System.Text;

namespace Redline.Hardware;

public enum PowerMode { Default, Eco, Balanced, Performance }

/// <summary>What was active before Redline first changed anything.</summary>
public sealed record OriginalPower(Guid Plan, Guid Overlay);

/// <summary>
/// Each mode is a Windows power plan copied from the user's own, which is never edited.
/// Going back to Default reactivates the original plan and deletes Redline's copies.
/// </summary>
public static class PowerModes
{
    sealed record Plan(PowerMode Mode, Guid Id, Guid Overlay, uint Boost, uint SaverAc, uint SaverDc, uint MaxMhz);

    static readonly Guid WindowsBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    static readonly Guid BestEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a"), BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    // Boost: 0 off, 2 aggressive, 3 efficient. Saver: 0 favours speed, 100 favours saving power. MaxMhz: 0 is no limit.
    static readonly Plan[] Plans =
    [
        new(PowerMode.Eco, new("7d1f0a52-3c1e-4b7a-9a55-52eb00000001"), BestEfficiency, 0, 80, 90, 0),
        new(PowerMode.Balanced, new("7d1f0a52-3c1e-4b7a-9a55-52eb00000002"), Guid.Empty, 3, 60, 75, 3700),
        new(PowerMode.Performance, new("7d1f0a52-3c1e-4b7a-9a55-52eb00000003"), BestPerformance, 2, 0, 25, 0),
    ];

    static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    static readonly Guid BoostMode = new("be337238-0d82-4146-a960-4f3749d470c7"), Preference = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"),
        MinState = new("893dee8e-2bef-41e0-89c6-b55d0929964c"), MaxState = new("bc5038f7-23e0-4960-96da-33abaf5935ec"),
        MaxFrequency = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");

    /// <summary>The name shown in the app.</summary>
    public static string NameOf(PowerMode mode) => mode == PowerMode.Default ? "Optimized (Acer)" : mode.ToString();

    public static PowerMode Current()
    {
        var active = ActivePlan();
        return Plans.FirstOrDefault(p => p.Id == active)?.Mode ?? PowerMode.Default;
    }

    /// <summary>The plan to return to, or null while one of Redline's own is active.</summary>
    public static OriginalPower? ReadOriginal()
    {
        if (Current() != PowerMode.Default) return null;
        return new(ActivePlan(), PowerGetEffectiveOverlayScheme(out var overlay) == 0 ? overlay : Guid.Empty);
    }

    public static void Apply(PowerMode mode, OriginalPower? original)
    {
        if (mode == PowerMode.Default)
        {
            var plan = original?.Plan ?? WindowsBalanced;
            if (PowerSetActiveScheme(0, plan) != 0) Check(PowerSetActiveScheme(0, WindowsBalanced), "switch back to your power plan");
            _ = PowerSetActiveOverlayScheme(original?.Overlay ?? Guid.Empty);
            foreach (var p in Plans) _ = PowerDeleteScheme(0, p.Id);   // fails harmlessly if never made
            return;
        }
        var target = Plans.First(p => p.Mode == mode);
        if (!Exists(target.Id))
        {
            IntPtr id = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.StructureToPtr(target.Id, id, false);
                IntPtr pointer = id;
                Check(PowerDuplicateScheme(0, original?.Plan ?? WindowsBalanced, ref pointer), "create a power plan");
            }
            finally { Marshal.FreeHGlobal(id); }
            var name = Encoding.Unicode.GetBytes($"Redline {mode}\0");
            _ = PowerWriteFriendlyName(0, target.Id, 0, 0, name, (uint)name.Length);
        }
        Write(target.Id, BoostMode, target.Boost, target.Boost);
        Write(target.Id, Preference, target.SaverAc, target.SaverDc);
        Write(target.Id, MinState, 5, 5);
        Write(target.Id, MaxState, 100, 100);
        Write(target.Id, MaxFrequency, target.MaxMhz, target.MaxMhz);
        Check(PowerSetActiveScheme(0, target.Id), "switch the power plan");
        // Windows' own power slider can override parts of a plan, so move it to match.
        _ = PowerSetActiveOverlayScheme(target.Overlay);
    }

    static void Write(Guid plan, Guid setting, uint ac, uint dc)
    {
        Check(PowerWriteACValueIndex(0, plan, Processor, setting, ac), "change a power plan");
        Check(PowerWriteDCValueIndex(0, plan, Processor, setting, dc), "change a power plan");
    }

    static bool Exists(Guid plan) { uint size = 0; return PowerReadFriendlyName(0, plan, 0, 0, 0, ref size) == 0 && size > 0; }

    static Guid ActivePlan()
    {
        if (Native.PowerGetActiveScheme(0, out var pointer) != 0) return Guid.Empty;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { Native.LocalFree(pointer); }
    }

    static void Check(uint error, string what)
    {
        if (error != 0) throw new InvalidOperationException($"Windows would not {what} ({new System.ComponentModel.Win32Exception((int)error).Message.TrimEnd('.')}).");
    }

    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, in Guid plan);
    [DllImport("powrprof.dll")] static extern uint PowerDuplicateScheme(IntPtr root, in Guid source, ref IntPtr destination);
    [DllImport("powrprof.dll")] static extern uint PowerDeleteScheme(IntPtr root, in Guid plan);
    [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, in Guid plan, IntPtr group, IntPtr setting, IntPtr buffer, ref uint size);
    [DllImport("powrprof.dll")] static extern uint PowerWriteFriendlyName(IntPtr root, in Guid plan, IntPtr group, IntPtr setting, byte[] name, uint size);
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, in Guid plan, in Guid group, in Guid setting, uint value);
    [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, in Guid plan, in Guid group, in Guid setting, uint value);
    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid overlay);
}
