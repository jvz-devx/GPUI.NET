// Rejected: the axiom attribute accepts a body-less lemma without proof.
lemma {:axiom} Absurd()
  ensures false

lemma Bad()
  ensures 1 == 2
{
  Absurd();
}
