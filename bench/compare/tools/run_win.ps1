# Windows runner for the Gpx vs Avalonia comparison (bench/compare/SPEC.md). Run it in the interactive session (a scheduled task
# with an interactive logon), not over SSH: windows must reach the desktop.
#   powershell -ExecutionPolicy Bypass -File run_win.ps1 -Out <dir> -Apps "gpx=<exe>","avalonia=<exe>" [-Reps 5] [-Only startup,idle-anim,...]
# Writes one JSON per run into <dir>\runs in the schema analyze.py reads (no presents: Windows has no external present hook here,
# so startup uses the in-app CMP_FIRST_FRAME marker; proc samples = working set and CPU time of the process every 200 ms).
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [Parameter(Mandatory = $true)][string[]]$Apps,
    [int]$Reps = 5,
    [string]$Only = "startup,idle-anim,idle-static,scroll"
)
$ErrorActionPreference = "Stop"
$seconds = @{ "idle-anim" = 30; "idle-static" = 30; "scroll" = 60; "type" = 20; "resize" = 20 }
$runs = Join-Path $Out "runs"
New-Item -ItemType Directory -Force -Path $runs | Out-Null
$freq = [System.Diagnostics.Stopwatch]::Frequency
function NowNs { [long]([System.Diagnostics.Stopwatch]::GetTimestamp() * (1e9 / $freq)) }

$appList = foreach ($a in $Apps) { $n, $p = $a.Split("=", 2); [pscustomobject]@{ Name = $n; Exe = $p } }
$idx = @(Get-ChildItem $runs -Filter *.json -ErrorAction SilentlyContinue).Count

function RunOnce($app, $kind, $idx) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $app.Exe
    $psi.UseShellExecute = $false
    $psi.RedirectStandardError = $true
    $psi.WorkingDirectory = Split-Path $app.Exe
    $psi.Environment["GPX_DIAG"] = "1"
    $psi.Environment["GPX_TRACE_STARTUP"] = "1"
    $psi.Environment["CMP_SETTLE"] = "2"
    if ($kind -like "startup*") { $psi.Environment["CMP_EXIT_AFTER_FIRST_FRAME"] = "1" }
    else {
        $psi.Environment["CMP_WORKLOAD"] = $(if ($kind -like "idle*") { "idle" } else { $kind })
        $psi.Environment["CMP_SECONDS"] = "$($seconds[$kind])"
        $psi.Environment["CMP_ANIM"] = $(if ($kind -eq "idle-static") { "0" } else { "1" })
    }
    $err = New-Object System.Text.StringBuilder
    $t0 = NowNs
    $p = [System.Diagnostics.Process]::Start($psi)
    $readTask = $p.StandardError.ReadToEndAsync()
    $samples = New-Object System.Collections.ArrayList
    $limit = (Get-Date).AddSeconds($seconds[$kind] + 60)
    while (-not $p.HasExited -and (Get-Date) -lt $limit) {
        try { $p.Refresh(); [void]$samples.Add(@((NowNs), $p.WorkingSet64, $p.TotalProcessorTime.TotalSeconds, $p.Threads.Count)) } catch { }
        Start-Sleep -Milliseconds 200
    }
    $rc = "timeout"
    if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() } else { $p.WaitForExit(); $rc = $p.ExitCode }
    $text = $readTask.Result
    $markers = @{}
    foreach ($line in $text -split "`r?`n") {
        if ($line -match '^(CMP_\w+|GPX_DIAG|GPX_FIRST_PRESENT|GPX_WGPU_SURFACE) (\{.*\})\s*$') {
            $tag = $Matches[1]
            if (-not $markers.ContainsKey($tag)) { $markers[$tag] = New-Object System.Collections.ArrayList }
            [void]$markers[$tag].Add(($Matches[2] | ConvertFrom-Json))
        }
    }
    $tag = "{0:D3}-{1}-{2}" -f $idx, $app.Name, $kind
    $rec = [ordered]@{ app = $app.Name; mode = "win32"; kind = $kind; idx = $idx; cold = $false; rc = $rc; spawn_ns = $t0;
        loadavg = @(); app_pages_cached_at_launch = $null; markers = $markers; presents = @(); proc = $samples; freq = @(); drm = @();
        stderr_tail = @(($text -split "`r?`n") | Where-Object { $_ -and $_ -notmatch '^(CMP_|GPX_)' } | Select-Object -Last 20) }
    # UTF-8 without a BOM (Windows PowerShell's Set-Content -Encoding UTF8 writes one, which Python's json.load rejects).
    [System.IO.File]::WriteAllText((Join-Path $runs "$tag.json"), ($rec | ConvertTo-Json -Depth 8 -Compress), (New-Object System.Text.UTF8Encoding $false))
    $ff = $markers["CMP_FIRST_FRAME"]
    $ms = if ($ff) { (($ff[0].t_ns - $t0) / 1e6) } else { "none" }
    "$tag rc=$rc first_frame_ms=$ms" | Tee-Object -Append -FilePath (Join-Path $Out "progress.log")
}

for ($rep = 0; $rep -lt $Reps; $rep++) {
    $order = if ($rep % 2 -eq 0) { $appList } else { [array]::Reverse(($r = @($appList))); $r }
    foreach ($kind in $Only.Split(",")) {
        foreach ($app in $order) {
            if ($kind -eq "startup") {
                RunOnce $app "startup-warm" $idx; $idx++
            } else { RunOnce $app $kind $idx; $idx++ }
            Start-Sleep -Seconds 1
        }
    }
}
"done" | Tee-Object -Append -FilePath (Join-Path $Out "progress.log")
