// Rejected: a precondition of false makes the lemma hold vacuously.
lemma Bad()
  requires false
  ensures 1 == 2
{
}
