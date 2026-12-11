using Gpx.Reliability;
using Gpx.Testing;

// Gpx.Reliability: soak/stress tests with memory sampling. Options: --filter, --results, --list (TestKit).
// QA_SCALE=<float> multiplies every cycle count (default 1; 0.2 for a quick pass, 5 for a long soak).
// Every sample is printed as "QA-SAMPLE <series> <cycle> <footprint MiB> <managed MiB>" and every verdict as "QA-BOUND ...".
return TestRunner.Run("Gpx.Reliability", args,
    HeadlessSoak.Register,
    MacSoak.Register,
    WgpuSoak.Register,
    ThreadSoak.Register);
