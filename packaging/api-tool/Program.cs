using System.Text;
using System.Text.Json;
using GpxApiTool;

// GpxApiTool — public API baselines for the packaged Gpx assemblies (lane N2). Usage:
//   GpxApiTool dump  <assembly.dll> [--out FILE]
//   GpxApiTool check --baselines DIR --report DIR [--update] <assembly.dll>...
// check: compares each assembly's current surface with DIR/<AssemblyName>.txt. Exit 0 = identical for every assembly;
// exit 1 = at least one difference or a missing baseline (report.txt lists breaking/changed lines apart from additions);
// --update rewrites the baselines (the reviewer then reviews the api/*.txt diff) and exits 0.
if (args.Length == 0) return Usage();
try
{
    return args[0] switch
    {
        "dump" => Dump(args[1..]),
        "check" => Check(args[1..]),
        _ => Usage(),
    };
}
catch (Exception e)
{
    Console.Error.WriteLine("GpxApiTool: " + e);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("usage: GpxApiTool dump <assembly.dll> [--out FILE] | check --baselines DIR --report DIR [--update] <assembly.dll>...");
    return 2;
}

static int Dump(string[] a)
{
    string? outFile = null; string? dll = null;
    for (int i = 0; i < a.Length; i++) { if (a[i] == "--out") outFile = a[++i]; else dll = a[i]; }
    if (dll == null) return Usage();
    var text = ApiDump.Load(dll).ToText();
    if (outFile != null) File.WriteAllText(outFile, text, new UTF8Encoding(false)); else Console.Write(text);
    return 0;
}

static int Check(string[] a)
{
    string? baselines = null, report = null; bool update = false; var dlls = new List<string>();
    for (int i = 0; i < a.Length; i++)
    {
        switch (a[i])
        {
            case "--baselines": baselines = a[++i]; break;
            case "--report": report = a[++i]; break;
            case "--update": update = true; break;
            default: dlls.Add(a[i]); break;
        }
    }
    if (baselines == null || report == null || dlls.Count == 0) return Usage();
    Directory.CreateDirectory(report);
    Directory.CreateDirectory(baselines);
    var sb = new StringBuilder();
    var summary = new List<Dictionary<string, object>>();
    int failing = 0;
    foreach (var dll in dlls.OrderBy(d => Path.GetFileNameWithoutExtension(d), StringComparer.Ordinal))
    {
        var dump = ApiDump.Load(dll, dlls);
        var current = dump.ToText();
        File.WriteAllText(Path.Combine(report, dump.AssemblyName + ".current.txt"), current, new UTF8Encoding(false));
        var basePath = Path.Combine(baselines, dump.AssemblyName + ".txt");
        int types = dump.Types.Count, members = dump.Types.Values.Sum(t => t.Members.Count);
        if (!File.Exists(basePath))
        {
            sb.Append("== ").Append(dump.AssemblyName).Append(": NO BASELINE (").Append(basePath).Append(")\n");
            if (update) { File.WriteAllText(basePath, current, new UTF8Encoding(false)); sb.Append("   created from the current surface (--update)\n"); }
            else failing++;
            summary.Add(new() { ["assembly"] = dump.AssemblyName, ["status"] = update ? "created" : "missing-baseline", ["types"] = types, ["members"] = members });
            continue;
        }
        var diff = Diff.Compare(ApiText.Parse(File.ReadAllText(basePath)), dump);
        if (diff.IsEmpty)
        {
            sb.Append("== ").Append(dump.AssemblyName).Append(": OK, matches baseline (").Append(types).Append(" types, ").Append(members).Append(" members)\n");
            summary.Add(new() { ["assembly"] = dump.AssemblyName, ["status"] = "ok", ["types"] = types, ["members"] = members, ["breaking"] = 0, ["additions"] = 0 });
            continue;
        }
        sb.Append("== ").Append(dump.AssemblyName).Append(": ").Append(update ? "UPDATED" : "DIFFERS").Append(" — ")
          .Append(diff.Breaking.Count).Append(" breaking/changed, ").Append(diff.Additions.Count).Append(" additions\n");
        diff.Write(sb);
        if (update) File.WriteAllText(basePath, current, new UTF8Encoding(false)); else failing++;
        summary.Add(new() { ["assembly"] = dump.AssemblyName, ["status"] = update ? "updated" : "differs", ["types"] = types, ["members"] = members, ["breaking"] = diff.Breaking.Count, ["additions"] = diff.Additions.Count });
    }
    string updateCommand = OperatingSystem.IsWindows() ? "dotnet run --file scripts/gx.cs -- api-check --update" : "packaging/api-check.sh --update";
    sb.Append(failing == 0 ? (update ? "api-check: baselines written; review the api/*.txt diff before accepting\n" : "api-check: OK\n")
                           : $"api-check: {failing} assembly(ies) differ from the reviewed baseline. Review, then accept with {updateCommand}\n");
    File.WriteAllText(Path.Combine(report, "report.txt"), sb.ToString(), new UTF8Encoding(false));
    File.WriteAllText(Path.Combine(report, "summary.json"), JsonSerializer.Serialize(summary, SummaryJson.Default.ListDictionaryStringObject), new UTF8Encoding(false));
    Console.Write(sb.ToString());
    return failing == 0 ? 0 : 1;
}
