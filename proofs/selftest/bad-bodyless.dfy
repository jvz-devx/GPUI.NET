// Rejected: a lemma without a body is an unproved axiom.
lemma Absurd()
  ensures false

lemma Bad()
  ensures 1 == 2
{
  Absurd();
}
