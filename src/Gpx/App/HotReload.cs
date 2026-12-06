// dotnet watch / Hot Reload hook: after a metadata update every window of every live app redraws (dev loop).
// M2 lane 2 (worker R): in Debug builds it also says, on stderr, when an edit was applied but cannot show up in the running app
// (a view/entity type gained instance fields, a constructor or field initializer changed, or Main / the Application.Run setup changed),
// instead of leaving the user with silently wrong state (HotReloadHints below). That check is compiled only into Debug builds of
// Gpx (#if DEBUG) and sits behind the runtime's MetadataUpdater feature switch, so Release / Native AOT binaries contain none of it.
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;
#if DEBUG
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
#endif

[assembly: MetadataUpdateHandler(typeof(Gpx.HotReload))]

namespace Gpx;

/// <summary>Hot Reload integration: refreshes all windows after code changes are applied (dotnet watch); in Debug builds it also
/// prints a <c>GPX_HOT_RELOAD_HINT</c> line for edits that were applied but need a restart to take effect.</summary>
public static class HotReload
{
    static readonly List<WeakReference<AppCore>> Apps = new();
    static readonly Lock Gate = new();

    /// <summary>Raised on the main thread after windows were refreshed for an update.</summary>
    public static event Action<Type[]?>? Updated;

#if DEBUG
    /// <summary>
    /// True when the restart hints (<see cref="HotReloadHints"/>) are compiled in and enabled: Debug builds of Gpx, unless the runtime's
    /// <c>System.Reflection.Metadata.MetadataUpdater.IsSupported</c> switch is off (the SDK sets it to false with Trim="true" for
    /// non-Debug app configurations, so a trimmed build substitutes false here and drops the hint call).
    /// </summary>
    [FeatureSwitchDefinition("System.Reflection.Metadata.MetadataUpdater.IsSupported")]
    public static bool HintsSupported => !AppContext.TryGetSwitch("System.Reflection.Metadata.MetadataUpdater.IsSupported", out bool on) || on;
#else
    /// <summary>False: Release builds of Gpx (every Native AOT publish) do not contain the hot-reload hint code.</summary>
    public static bool HintsSupported => false;
#endif

    internal static void Register(AppCore core)
    {
        lock (Gate) Apps.Add(new(core));
#if DEBUG
        // Baseline only when updates can really happen (dotnet watch sets DOTNET_MODIFIABLE_ASSEMBLIES=debug): plain runs pay nothing.
        if (HintsSupported && MetadataUpdater.IsSupported) HotReloadHints.BaselineLoadedAssemblies();
#endif
    }
    internal static void Unregister(AppCore core) { lock (Gate) Apps.RemoveAll(w => !w.TryGetTarget(out var c) || c == core); }

    /// <summary>Called by the runtime (MetadataUpdateHandler).</summary>
    public static void ClearCache(Type[]? updatedTypes) { }

    /// <summary>Called by the runtime (MetadataUpdateHandler): in Debug builds prints restart hints for the updated types, then
    /// redraws every window.</summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        // Trace line for the dev-loop benchmark (coord/issues/E-trace-format.md): stderr, one line, same clock as Stopwatch.
        try
        {
            var types = updatedTypes is null ? "" : string.Join(",", updatedTypes.Select(t => "\"" + (t.FullName ?? t.Name).Replace("\"", "") + "\""));
            Console.Error.WriteLine($"GPX_HOT_RELOAD {{\"uptime_ns\":{System.Diagnostics.Stopwatch.GetTimestamp()},\"types\":[{types}]}}");
        }
        catch { }
#if DEBUG
        if (HintsSupported) HotReloadHints.Report(updatedTypes);
#endif
        List<AppCore> cores = new();
        lock (Gate) foreach (var w in Apps) if (w.TryGetTarget(out var c)) cores.Add(c);
        foreach (var c in cores)
            c.Platform.Dispatcher.DispatchOnMainThread(() =>
            {
                if (c.ShutDown) return;
                c.Batch(() => { foreach (var win in c.Windows.ToArray()) win.RefreshForHotReload(); });
                Updated?.Invoke(updatedTypes);
            });
    }
}

#if DEBUG
/// <summary>What a type looked like to the hot-reload check: its declared instance fields, a hash of its instance constructors' IL
/// (field initializers are compiled into the constructors), and for the entry point's type a hash of Main and its lambdas.</summary>
/// <param name="TypeName">Full name of the type the shape was taken from.</param>
/// <param name="InstanceFields">Declared instance field names, sorted (compiler-generated backing fields included).</param>
/// <param name="ConstructorHash">SHA-256 of the instance constructors' IL, or "" when there is none.</param>
/// <param name="SetupHash">SHA-256 of Main and of lambdas declared in Main (Application.Run setup), or null for other types.</param>
public sealed record HotReloadShape(string TypeName, IReadOnlyList<string> InstanceFields, string ConstructorHash, string? SetupHash);

/// <summary>
/// Dev-loop restart hints (Debug builds of Gpx only): after a metadata update, compares each updated type with what it looked like
/// before and prints one <c>GPX_HOT_RELOAD_HINT</c> line when the edit was applied but the running app cannot show it. Uses reflection
/// (fields, constructor IL); it exists only in Debug builds, which are never trimmed by ./gx, and is not part of Release / AOT output.
/// </summary>
public static class HotReloadHints
{
    const string Why = "Debug-only dev-loop check (compiled only into Debug builds of Gpx, which ./gx never trims or AOT-compiles); it inspects the app's own types after a hot-reload update.";
    static readonly Lock Gate = new();
    static readonly Dictionary<Type, HotReloadShape> Shapes = new();
    static bool s_baselined;

    /// <summary>Raised (on the updating thread) with each hint line before it is written to stderr.</summary>
    public static event Action<string>? Hint;

    internal static void Report(Type[]? updatedTypes)
    {
        try
        {
            foreach (var line in CheckUpdatedTypes(updatedTypes))
            {
                Hint?.Invoke(line);
                Console.Error.WriteLine(line);
            }
        }
        catch (Exception e) { try { Console.Error.WriteLine("GPX_HOT_RELOAD_HINT check failed: " + e.Message); } catch { } }
    }

    /// <summary>Records what a type looks like now (or, for tests, the given shape) as the baseline the next update is compared with.</summary>
    public static void Baseline(Type type, HotReloadShape? shape = null)
    {
        lock (Gate) Shapes[type] = shape ?? Shape(type);
    }

    /// <summary>Compares each updated type with its baseline, re-baselines it, and returns the hint lines (empty when every edit
    /// shows up by itself). Types without a baseline (new types, assemblies loaded after start) are baselined silently.</summary>
    public static IReadOnlyList<string> CheckUpdatedTypes(Type[]? updatedTypes)
    {
        var lines = new List<string>();
        if (updatedTypes is null) return lines;
        lock (Gate)
        {
            if (!s_baselined && MetadataUpdater.IsSupported) BaselineLoadedAssemblies();
            foreach (var t in updatedTypes.Distinct())
            {
                HotReloadShape now;
                try { now = Shape(t); } catch { continue; }
                // One line per finding: a setup edit updates Program and its closure classes, which all describe as "Program".
                if (Shapes.TryGetValue(t, out var before) && Describe(t, before, now) is { } line && !lines.Contains(line)) lines.Add(line);
                Shapes[t] = now;
            }
        }
        return lines;
    }

    /// <summary>The hint for one type, or null when the edit needs no restart.</summary>
    public static string? Describe(Type type, HotReloadShape before, HotReloadShape after)
    {
        string name = type.FullName ?? type.Name;
        if (before.SetupHash is not null && after.SetupHash is not null && before.SetupHash != after.SetupHash)
        {
            var program = type;
            while (program.DeclaringType is { } outer) program = outer;   // Program+<>c, Program+<>c__DisplayClass0_0 -> Program
            return $"GPX_HOT_RELOAD_HINT {program.FullName ?? program.Name}: Main / Application.Run setup changed; that code already ran and does not run again " +
                   "(windows, key bindings, startup state stay as they were); press Ctrl+R in the dotnet watch terminal to restart";
        }
        if (IsCompilerGenerated(type)) return null;   // closures gain fields when a lambda captures a new variable: not user state
        var added = after.InstanceFields.Except(before.InstanceFields, StringComparer.Ordinal).ToList();
        if (added.Count > 0)
            return $"GPX_HOT_RELOAD_HINT {name} gained field(s) {string.Join(", ", added)}; existing instances keep default values " +
                   "(field initializers and constructors do not re-run); press Ctrl+R in the dotnet watch terminal to restart";
        if (before.ConstructorHash != after.ConstructorHash)
            return $"GPX_HOT_RELOAD_HINT {name}: constructor or field initializer changed; existing instances were built with the old code " +
                   "(only new instances use it); press Ctrl+R in the dotnet watch terminal to restart";
        return null;
    }

    /// <summary>The current shape of a type (fields, constructor IL hash, setup hash for the entry point's type).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = Why)]
    public static HotReloadShape Shape(Type type)
    {
        const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var fields = type.GetFields(Inst).Select(f => f.Name).Order(StringComparer.Ordinal).ToArray();
        var ctorHash = HashIl(type.GetConstructors(Inst).OrderBy(c => c.ToString(), StringComparer.Ordinal));
        return new HotReloadShape(type.FullName ?? type.Name, fields, ctorHash, SetupHash(type));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = Why)]
    static string? SetupHash(Type type)
    {
        var entry = Assembly.GetEntryAssembly()?.EntryPoint;
        if (entry?.DeclaringType is not { } program) return null;
        bool inProgram = type == program || (type.DeclaringType is { } d && (d == program || d.DeclaringType == program));
        if (!inProgram) return null;
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        // Main itself, and lambdas the compiler emitted for it ("<Main>b__0_0" in Program or in its closure class Program+<>c).
        var methods = type.GetMethods(All).Where(m => m == entry || m.Name.StartsWith("<" + entry.Name + ">", StringComparison.Ordinal))
            .OrderBy(m => m.Name, StringComparer.Ordinal);
        return HashIl(methods);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = Why)]
    static string HashIl(IEnumerable<MethodBase> methods)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int n = 0;
        foreach (var m in methods)
        {
            n++;
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes(m.Name + "\n"));
            try { if (m.GetMethodBody()?.GetILAsByteArray() is { } il) sha.AppendData(il); } catch { }
        }
        return n == 0 ? "" : Convert.ToHexString(sha.GetHashAndReset());
    }

    static bool IsCompilerGenerated(Type t)
    {
        for (var x = t; x is not null; x = x.DeclaringType)
            if (x.Name.Contains('<') || x.IsDefined(typeof(CompilerGeneratedAttribute), false)) return true;
        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = Why)]
    internal static void BaselineLoadedAssemblies()
    {
        lock (Gate)
        {
            if (s_baselined) return;
            s_baselined = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic || IsFramework(asm.GetName().Name)) continue;
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t is not null).ToArray()!; }
                foreach (var t in types)
                    if (!Shapes.ContainsKey(t)) try { Shapes[t] = Shape(t); } catch { }
            }
        }
    }

    static bool IsFramework(string? name) => name is null || name is "mscorlib" or "netstandard"
        || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal);
}
#endif
