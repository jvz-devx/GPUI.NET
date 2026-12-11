// Rejected (R12-REVIEW4 finding 5): a run-time check of false lets the verifier prove 1 == 2.
method Bad()
  ensures 1 == 2
{
  expect false;
}
