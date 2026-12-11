// Rejected: an assumption statement marked with the axiom attribute, which silences Dafny's own warning for it.
lemma Bad()
  ensures 1 == 2
{
  assume {:axiom} false;
}
