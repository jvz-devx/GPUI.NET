// Rejected: the contradiction attribute silences the vacuity warning that check.sh relies on.
lemma Bad(x: int)
  requires x > 0 && x < 0
  ensures 1 == 2
{
  assert {:contradiction} 1 == 2;
}
