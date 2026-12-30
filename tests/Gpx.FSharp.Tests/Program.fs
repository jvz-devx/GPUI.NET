module Gpx.FSharp.Tests.Program

open Gpx.Testing
open Gpx.FSharp.Tests

// Options: --filter, --results, --list, --only (TestKit).
[<EntryPoint>]
let main args =
    TestRunner.Run("Gpx.FSharp.Tests", args, HelperTests.register, SampleTests.register)
