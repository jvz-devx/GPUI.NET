// Rejected: preconditions that contradict each other make the lemma hold vacuously. Only Dafny's
// --warn-contradictory-assumptions catches this one.
lemma Bad(x: int)
  requires x > 0 && x < 0
  ensures 1 == 2
{
}
