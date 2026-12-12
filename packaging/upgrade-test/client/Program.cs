using System.Diagnostics;
using Upgrade;

var assembly = typeof(Probe).Assembly;
if (assembly.GetName().Version?.ToString() != "1.0.0.0") return 1;
if (FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion != "1.0.1.0") return 2;
return new Probe().Read(index: 12) == 12 ? 0 : 3;
