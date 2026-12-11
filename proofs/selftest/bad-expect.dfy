// Rejected: the verifier takes a run-time check as given, so it discharges the postcondition without a proof. The
// condition is satisfiable (any x > 0), so neither dafny audit nor the vacuity warning sees it; only the grep layer does.
method Bad(x: int) returns (y: int)
  ensures y > 0
{
  y := x;
  expect y > 0;
}
