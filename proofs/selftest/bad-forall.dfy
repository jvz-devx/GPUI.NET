// Rejected: a forall statement without a body assumes its conclusion.
lemma Bad()
  ensures 1 == 2
{
  forall x: int | x > 0
    ensures false;
}
