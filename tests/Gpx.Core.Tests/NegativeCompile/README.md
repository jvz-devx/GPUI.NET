# Async callback compile probes

Build the project once per case. Each build must fail with **CS0619** on the
named callback. The diagnostic must mention `cx.Spawn` and the cast to
`Action<...>` for throw-only lambdas. A warning or an unrelated build error
does not pass the check.

```sh
project=tests/Gpx.Core.Tests/NegativeCompile/NegativeCompile.csproj
for case in Listener OnClick Observe Subscribe OnAction Defer KitButtonClick KitSwitchChange TextInputSubmit WindowHandleUpdate; do
    dotnet build "$project" -c Release -p:NegativeCompileCase="$case"
done
```

`OnClick`, `Observe`, `Subscribe`, `OnAction` and `Defer` correspond to P5 E,
F, G, H and N. `Listener` covers the existing guard. `KitButtonClick`,
`KitSwitchChange` and `TextInputSubmit` exercise component callbacks. `WindowHandleUpdate` checks that an async lambda cannot
escape the guard by inferring `Update<Task>`. `OnClickValueTaskExpression` checks that a
lambda which is not async but returns a `ValueTask` also hits the guard. The `.cs.txt` files are not
included in normal builds.
