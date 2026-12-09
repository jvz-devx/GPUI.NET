using System.Globalization;
using System.Text;

namespace Gpx.HeadlessBench;

/// <summary>Writes results to stdout. Everything else the harness prints goes to stderr, so stdout is the table or pure JSONL.</summary>
static class Output
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Table(IReadOnlyList<Result> results, TextWriter writer)
    {
        int width = "scenario".Length;
        foreach (var r in results) width = Math.Max(width, r.Scenario.Id.Length);
        writer.WriteLine($"{"scenario".PadRight(width)}  {"p50_ms",10}  {"p95_ms",10}  {"mean_ms",10}  {"alloc_bytes_per_iter",20}  {"gc0",4}  {"gc1",4}  {"gc2",4}  checksum");
        foreach (var r in results)
        {
            if (r.Status != "ok")
            {
                writer.WriteLine($"{r.Scenario.Id.PadRight(width)}  {"-",10}  {"-",10}  {"-",10}  {"-",20}  {"-",4}  {"-",4}  {"-",4}  {r.Status}: {r.Message}");
                continue;
            }
            writer.WriteLine(string.Create(Inv,
                $"{r.Scenario.Id.PadRight(width)}  {r.P50,10:F4}  {r.P95,10:F4}  {r.Mean,10:F4}  {r.BytesPerIter,20}  {r.Gc0,4}  {r.Gc1,4}  {r.Gc2,4}  {r.Checksum:x16}{(r.ChecksumStable ? "" : "  UNSTABLE")}"));
        }
    }

    /// <summary>One flat JSON object per scenario. Written by hand: no reflection, so nothing for the AOT compiler to warn about.</summary>
    public static void Jsonl(IReadOnlyList<Result> results, TextWriter writer)
    {
        var sb = new StringBuilder(512);
        foreach (var r in results)
        {
            sb.Clear();
            sb.Append('{');
            Str(sb, "scenario", r.Scenario.Id); sb.Append(',');
            Str(sb, "suite", r.Scenario.Suite); sb.Append(',');
            Str(sb, "runtime", RuntimeInfo.Name); sb.Append(',');
            Str(sb, "status", r.Status); sb.Append(',');
            Num(sb, "rounds", r.Rounds); sb.Append(',');
            Num(sb, "iters", r.Iterations); sb.Append(',');
            Num(sb, "p50_ms", r.P50); sb.Append(',');
            Num(sb, "p95_ms", r.P95); sb.Append(',');
            Num(sb, "mean_ms", r.Mean); sb.Append(',');
            Num(sb, "min_ms", r.Min); sb.Append(',');
            Num(sb, "alloc_bytes_per_iter", r.BytesPerIter); sb.Append(',');
            Num(sb, "gc0", r.Gc0); sb.Append(',');
            Num(sb, "gc1", r.Gc1); sb.Append(',');
            Num(sb, "gc2", r.Gc2); sb.Append(',');
            Str(sb, "checksum", r.Status == "ok" ? r.Checksum.ToString("x16", Inv) : ""); sb.Append(',');
            sb.Append("\"checksum_stable\":").Append(r.ChecksumStable ? "true" : "false").Append(',');
            sb.Append("\"round_p50_ms\":[");
            for (int i = 0; i < r.RoundP50Ms.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(r.RoundP50Ms[i].ToString("F6", Inv));
            }
            sb.Append("],");
            Str(sb, "detail", r.Detail); sb.Append(',');
            Str(sb, "message", r.Message);
            sb.Append('}');
            writer.WriteLine(sb.ToString());
        }
    }

    static void Num(StringBuilder sb, string key, long value) => sb.Append('"').Append(key).Append("\":").Append(value.ToString(Inv));
    static void Num(StringBuilder sb, string key, double value) => sb.Append('"').Append(key).Append("\":").Append(value.ToString("F6", Inv));

    static void Str(StringBuilder sb, string key, string value)
    {
        sb.Append('"').Append(key).Append("\":\"");
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", Inv));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
