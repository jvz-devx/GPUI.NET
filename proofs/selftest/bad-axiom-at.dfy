// Rejected (R12-REVIEW4 finding 5): the at-sign form of the axiom attribute accepts a body-less lemma without proof.
@Axiom
lemma Absurd()
  ensures false

lemma Bad()
  ensures 1 == 2
{
  Absurd();
}
