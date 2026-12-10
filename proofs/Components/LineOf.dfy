// Model of TextInput.LineOf (src/Gpx.Components/TextInput.cs): the index of the line that contains a UTF-16 offset,
// found by binary search over the line starts. Tied to the C# by the property test
// "invariant/LineOf: matches the linear-scan model on sorted starts" in tests/Gpx.Core.Tests/InvariantProperties.cs.
//
// Implicit invariants made explicit:
//   I1 starts is non-empty (C# indexes starts[0] through callers; LineOf itself returns 0 for an empty array).
//   I2 starts is strictly increasing with starts[0] == 0 (TextInput builds it from '\n' positions, start = end + 1).
//   I3 lo + hi + 1 does not overflow int32. Holds when |starts| <= 2^30; .NET strings are shorter than 2^30 chars, and
//      TextInput has at most Text.Length + 1 lines, so the bound is met. The bound is tight: see OverflowWitness.

const INT_MAX: int := 0x7FFF_FFFF
const MAX_LINES: int := 0x4000_0000

predicate Sorted(s: seq<int>) { forall i, j :: 0 <= i < j < |s| ==> s[i] < s[j] }

method LineOf(starts: seq<int>, offset: int) returns (lo: int)
  requires |starts| > 0                 // I1
  requires |starts| <= MAX_LINES        // I3 precondition
  ensures 0 <= lo < |starts|
  // Whatever the input: lo is a local boundary (never reads out of range).
  ensures lo > 0 ==> starts[lo] <= offset
  ensures lo == |starts| - 1 || starts[lo + 1] > offset
  // Under I2: lo is exactly the last line start at or before offset.
  ensures Sorted(starts) && starts[0] <= offset ==>
            starts[lo] <= offset && forall k :: lo < k < |starts| ==> starts[k] > offset
{
  lo := 0;
  var hi := |starts| - 1;
  while lo < hi
    invariant 0 <= lo <= hi < |starts|
    invariant lo > 0 ==> starts[lo] <= offset
    invariant hi == |starts| - 1 || starts[hi + 1] > offset
    decreases hi - lo
  {
    assert lo + hi + 1 <= INT_MAX;      // I3: the C# int sum never overflows
    var mid := (lo + hi + 1) / 2;       // C# '>> 1' on a non-negative int is floor division by 2
    if starts[mid] <= offset { lo := mid; } else { hi := mid - 1; }
  }
}

// I3 is tight: with MAX_LINES + 2 starts, all at or before the offset, the search reaches lo = 2^30, hi = 2^30 + 1,
// where lo + hi + 1 exceeds INT_MAX. Unreachable from TextInput (I3 above), so this is a precondition, not a bug.
lemma OverflowWitness()
  ensures var lo, hi := MAX_LINES, MAX_LINES + 1; 0 <= lo < hi < MAX_LINES + 2 && lo + hi + 1 > INT_MAX
{
}
