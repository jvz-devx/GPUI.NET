using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Gpx.Analyzers;

/// <summary>GPX0103: a constant argument that a Gpx API always rejects with an exception. Each check mirrors one runtime guard and
/// reports only values that guard throws for on every host:
/// <list type="bullet">
/// <item><c>ImageSource.Uri</c>: text (or <c>new Uri(text)</c>) that does not start with <c>http:</c> or <c>https:</c> (Img.cs).</item>
/// <item><c>App.OpenUrl</c>: text with no <c>:</c> that is not rooted (<c>/</c>, <c>\</c>), so not an absolute URI on any OS.</item>
/// <item><c>App.OpenWithSystem</c>: null or empty.</item>
/// <item><c>new Animation(duration)</c>: a <c>TimeSpan</c> built from constants that is at least one tick negative.</item>
/// <item><c>WithAnimations</c>: null, <c>[]</c>, an empty array or <c>Array.Empty</c>.</item>
/// <item><c>SurfaceSource.Create</c>: <c>maxFramesInFlight</c> below 1.</item>
/// </list></summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RejectedArgumentAnalyzer : DiagnosticAnalyzer
{
    enum Check { ImageUri, OpenUrl, OpenWithSystem, AnimationDuration, Animations, FramesInFlight }

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(GpxRules.RejectedArgument);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (GpxSymbols.TryCreate(start.Compilation) is not { } gpx) return;
            var compilation = start.Compilation;
            var checks = new Dictionary<IMethodSymbol, (Check Check, string Api)>(SymbolEqualityComparer.Default);
            void Add(INamedTypeSymbol? type, string name, Check check, string api)
            {
                if (type is null) return;
                foreach (var member in type.GetMembers(name))
                    if (member is IMethodSymbol method) checks[method] = (check, api);
            }
            Add(compilation.GetTypeByMetadataName("Gpx.ImageSource"), "Uri", Check.ImageUri, "ImageSource.Uri");
            Add(gpx.App, "OpenUrl", Check.OpenUrl, "App.OpenUrl");
            Add(gpx.App, "OpenWithSystem", Check.OpenWithSystem, "App.OpenWithSystem");
            Add(compilation.GetTypeByMetadataName("Gpx.Animation"), WellKnownMemberNames.InstanceConstructorName, Check.AnimationDuration, "new Animation");
            Add(compilation.GetTypeByMetadataName("Gpx.AnimationExtensions"), "WithAnimations", Check.Animations, "WithAnimations");
            Add(compilation.GetTypeByMetadataName("Gpx.SurfaceSource"), "Create", Check.FramesInFlight, "SurfaceSource.Create");
            if (checks.Count == 0) return;
            var symbols = new Bcl(compilation);
            start.RegisterOperationAction(operation =>
            {
                var (method, arguments) = KeymapText.Call(operation.Operation);
                if (method is null || !checks.TryGetValue(method.OriginalDefinition, out var entry)) return;
                foreach (var argument in arguments)
                {
                    if (argument.ArgumentKind == ArgumentKind.DefaultValue || argument.Parameter is not { } parameter) continue;
                    if (Reject(entry.Check, parameter, argument.Value, symbols) is not { } rejection) continue;
                    operation.ReportDiagnostic(Diagnostic.Create(GpxRules.RejectedArgument, argument.Value.Syntax.GetLocation(),
                        entry.Api, rejection.Reason, rejection.Fix));
                }
            }, OperationKind.Invocation, OperationKind.ObjectCreation);
        });
    }

    sealed class Bcl(Compilation compilation)
    {
        public readonly INamedTypeSymbol? Uri = compilation.GetTypeByMetadataName("System.Uri");
        public readonly INamedTypeSymbol? UriKind = compilation.GetTypeByMetadataName("System.UriKind");
        public readonly INamedTypeSymbol? TimeSpan = compilation.GetTypeByMetadataName("System.TimeSpan");
        public readonly INamedTypeSymbol? Array = compilation.GetTypeByMetadataName("System.Array");
        public readonly INamedTypeSymbol? ReadOnlyList = compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyList`1");
    }

    static (string Reason, string Fix)? Reject(Check check, IParameterSymbol parameter, IOperation value, Bcl bcl)
    {
        switch (check)
        {
            case Check.ImageUri:
            {
                string? text = value.ConstantValue.Value as string;
                bool relative = false;
                if (text is null && Unwrap(value) is IObjectCreationOperation creation && Same(creation.Constructor?.ContainingType, bcl.Uri) &&
                    creation.Arguments.Length > 0 && creation.Arguments[0].Value.ConstantValue.Value is string uriText)
                {
                    text = uriText;
                    // new Uri(text, UriKind.Relative) has no scheme: reading Scheme throws.
                    relative = creation.Arguments.Any(a => Same(a.Parameter?.Type, bcl.UriKind) && a.Value.ConstantValue.Value is 2);
                }
                if (text is null) return null;
                string trimmed = text.Trim();
                if (!relative && (StartsWith(trimmed, "http:") || StartsWith(trimmed, "https:"))) return null;
                return ($"'{KeymapText.Show(text)}' is not an http or https URL", "use ImageSource.Path for files and assets, or an https:// URL");
            }
            case Check.OpenUrl:
            {
                if (value.ConstantValue.Value is not string text) return null;
                string trimmed = text.Trim();
                // Uri.TryCreate(..., Absolute) also accepts rooted paths on Unix, so only text that is relative on every OS is reported.
                if (trimmed.IndexOf(':') >= 0 || trimmed.StartsWith("/", StringComparison.Ordinal) || trimmed.StartsWith("\\", StringComparison.Ordinal)) return null;
                return ($"'{KeymapText.Show(text)}' is not an absolute URL", "include the scheme, e.g. https://example.com or file:///path");
            }
            case Check.OpenWithSystem:
                return value.ConstantValue is { HasValue: true, Value: null or "" }
                    ? ("the path is null or empty", "pass the file or directory to open")
                    : null;
            case Check.AnimationDuration:
                return Same(parameter.Type, bcl.TimeSpan) && Ticks(value, bcl) is <= -1
                    ? ("the duration is negative", "pass a duration of zero or more, e.g. TimeSpan.FromMilliseconds(200)")
                    : null;
            case Check.Animations:
                return Same(parameter.Type.OriginalDefinition, bcl.ReadOnlyList) && IsEmptyList(Unwrap(value), bcl)
                    ? ("the list of animations is null or empty", "pass at least one Animation, e.g. [new Animation(TimeSpan.FromMilliseconds(200))], or use WithAnimation")
                    : null;
            default:
                return parameter.Type.SpecialType == SpecialType.System_Int32 && value.ConstantValue.Value is int frames && frames < 1
                    ? ($"maxFramesInFlight is {frames}, below 1", "pass 1 (strict handoff) or 2-3 (pipelined producer)")
                    : null;
        }
    }

    static bool StartsWith(string text, string prefix) => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    static bool Same(ISymbol? a, ISymbol? b) => b is not null && SymbolEqualityComparer.Default.Equals(a, b);

    /// <summary>The operand under conversions that call no user-defined operator.</summary>
    static IOperation Unwrap(IOperation value)
    {
        while (value is IConversionOperation { OperatorMethod: null } conversion) value = conversion.Operand;
        return value;
    }

    static bool IsEmptyList(IOperation value, Bcl bcl) => value switch
    {
        _ when value.ConstantValue is { HasValue: true, Value: null } => true,
        ICollectionExpressionOperation collection => collection.Elements.Length == 0,
        IArrayCreationOperation array => array.Initializer is { } init ? init.ElementValues.Length == 0
            : array.DimensionSizes.Length == 1 && array.DimensionSizes[0].ConstantValue.Value is 0,
        IInvocationOperation { TargetMethod: { Name: "Empty", IsGenericMethod: true } empty } => Same(empty.ContainingType, bcl.Array),
        _ => false,
    };

    /// <summary>The ticks of a TimeSpan built only from constants (<c>TimeSpan.FromX</c>, <c>new TimeSpan(...)</c>, <c>TimeSpan.Zero</c>
    /// and <c>MinValue</c>, unary minus and plus, + and -), or null. Computed in double: the sign is what matters, and a double
    /// FromX truncates toward zero, so only values at least one tick below zero are negative at run time.</summary>
    static double? Ticks(IOperation value, Bcl bcl)
    {
        value = Unwrap(value);
        switch (value)
        {
            case IDefaultValueOperation:
                return 0;
            case IFieldReferenceOperation field when Same(field.Field.ContainingType, bcl.TimeSpan):
                return field.Field.Name switch { "Zero" => 0, "MinValue" => long.MinValue, "MaxValue" => long.MaxValue, _ => null };
            case IUnaryOperation unary when Same(unary.OperatorMethod?.ContainingType, bcl.TimeSpan):
                return Ticks(unary.Operand, bcl) is { } operand
                    ? unary.OperatorKind switch { UnaryOperatorKind.Minus => -operand, UnaryOperatorKind.Plus => operand, _ => null }
                    : null;
            case IBinaryOperation binary when Same(binary.OperatorMethod?.ContainingType, bcl.TimeSpan):
                return Ticks(binary.LeftOperand, bcl) is { } left && Ticks(binary.RightOperand, bcl) is { } right
                    ? binary.OperatorKind switch { BinaryOperatorKind.Add => left + right, BinaryOperatorKind.Subtract => left - right, _ => null }
                    : null;
            case IInvocationOperation call when call.TargetMethod.IsStatic && Same(call.TargetMethod.ContainingType, bcl.TimeSpan) &&
                                                call.TargetMethod.Name.StartsWith("From", StringComparison.Ordinal):
                return Sum(call.Arguments, call.TargetMethod.Name.Substring(4));
            case IObjectCreationOperation creation when Same(creation.Constructor?.ContainingType, bcl.TimeSpan):
                return Sum(creation.Arguments, "Ticks");
            default:
                return null;
        }
    }

    /// <summary>Σ argument × ticks per unit, the unit named by the parameter (days, hours, ..., ticks) or, for a single <c>value</c>
    /// parameter, by the method (<c>FromSeconds</c>).</summary>
    static double? Sum(ImmutableArray<IArgumentOperation> arguments, string unit)
    {
        double total = 0;
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter || argument.Value.ConstantValue is not { HasValue: true, Value: { } constant }) return null;
            double? scale = TicksPer(parameter.Name == "value" ? unit : parameter.Name);
            if (scale is null) return null;
            double number;
            try { number = Convert.ToDouble(constant, System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception e) when (e is InvalidCastException or FormatException) { return null; }
            total += number * scale.Value;
        }
        return total;
    }

    static double? TicksPer(string unit) => unit.ToLowerInvariant() switch
    {
        "days" => 864e9,
        "hours" => 36e9,
        "minutes" => 6e8,
        "seconds" => 1e7,
        "milliseconds" => 1e4,
        "microseconds" => 10,
        "ticks" => 1,
        _ => null,
    };
}
