// Rejected: a loop without a body assumes its invariant afterwards.
method Bad()
  ensures 1 == 2
{
  var x := 0;
  while x < 1
    invariant false
}
