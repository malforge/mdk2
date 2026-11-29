// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     Finds the extension method calls in a mod file that a namespace the game imports gives a competing method for.
    /// </summary>
    sealed class AmbiguousExtensionCheck
    {
        readonly Dictionary<string, List<IMethodSymbol>> _gameExtensionsByName;

        /// <summary>
        ///     Creates a check against the extension methods the game imports into the compilation being analyzed.
        /// </summary>
        public AmbiguousExtensionCheck(GameImportedTypes gameTypes, Compilation compilation)
        {
            _gameExtensionsByName = new Dictionary<string, List<IMethodSymbol>>();
            foreach (var type in gameTypes.Types)
            {
                if (!type.IsStatic || !type.MightContainExtensionMethods)
                    continue;
                foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
                {
                    if (!method.IsExtensionMethod || !compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
                        continue;
                    if (!_gameExtensionsByName.TryGetValue(method.Name, out var list))
                    {
                        list = new List<IMethodSymbol>();
                        _gameExtensionsByName.Add(method.Name, list);
                    }

                    list.Add(method);
                }
            }
        }

        /// <summary>
        ///     Returns true if no namespace the game imports holds an extension method the compilation can use.
        /// </summary>
        public bool IsEmpty => _gameExtensionsByName.Count == 0;

        /// <summary>
        ///     Reports every extension method call in the file of <paramref name="context" /> that may resolve differently in the game.
        /// </summary>
        /// <param name="context">The file being analyzed.</param>
        /// <param name="imports">What the file imports with using directives at its top.</param>
        public void Analyze(SemanticModelAnalysisContext context, TopLevelImports imports)
        {
            var model = context.SemanticModel;
            var cancellationToken = context.CancellationToken;
            var root = model.SyntaxTree.GetRoot(cancellationToken);

            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (!TryGetCall(invocation, out var name, out var receiver))
                    continue;
                if (!_gameExtensionsByName.TryGetValue(name.Identifier.ValueText, out var gameMethods))
                    continue;
                if (!(model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol called) || called.ReducedFrom == null)
                    continue;
                if (IsFoundBeforeTopLevelUsings(invocation, called.ReducedFrom.ContainingType, model, cancellationToken))
                    continue;

                var receiverType = model.GetTypeInfo(receiver, cancellationToken).Type;
                if (receiverType == null)
                    continue;
                // value?.Method() calls the method on the value inside a nullable value type.
                if (invocation.Expression is MemberBindingExpressionSyntax
                    && receiverType is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                    receiverType = nullable.TypeArguments[0];

                var competitor = gameMethods.FirstOrDefault(method =>
                    !imports.Namespaces.Contains(method.ContainingType.ContainingNamespace.ToDisplayString())
                    && !imports.StaticTypes.Contains(method.ContainingType.OriginalDefinition.ToDisplayString())
                    && !SymbolEqualityComparer.Default.Equals(method.OriginalDefinition, called.ReducedFrom.OriginalDefinition)
                    && Fits(method, receiverType, invocation, name, model)
                    && !IsBeaten(method.ReduceExtensionMethod(receiverType), called, receiverType, invocation.ArgumentList, model));
                if (competitor == null)
                    continue;

                context.ReportDiagnostic(Diagnostic.Create(
                    GameSourceEditAnalyzer.ExtensionChoiceInGameRule,
                    name.GetLocation(),
                    name.Identifier.ValueText,
                    competitor.ContainingType.ContainingNamespace.ToDisplayString(),
                    competitor.ContainingType.ToDisplayString() + "." + competitor.Name));
            }
        }

        static bool TryGetCall(InvocationExpressionSyntax invocation, out SimpleNameSyntax name, out ExpressionSyntax receiver)
        {
            switch (invocation.Expression)
            {
                case MemberAccessExpressionSyntax memberAccess:
                    name = memberAccess.Name;
                    receiver = memberAccess.Expression;
                    return true;
                case MemberBindingExpressionSyntax memberBinding:
                    name = memberBinding.Name;
                    receiver = ConditionalReceiver(invocation);
                    return receiver != null;
                default:
                    name = null;
                    receiver = null;
                    return false;
            }
        }

        static ExpressionSyntax ConditionalReceiver(SyntaxNode memberBindingCall)
        {
            // A member binding takes the receiver of the nearest ?. whose right side holds it. The call may sit deeper
            // in that right side, as in value?.Method().Other or value?.Method()?.Other.
            for (SyntaxNode child = memberBindingCall, parent = memberBindingCall.Parent; parent != null; child = parent, parent = parent.Parent)
            {
                if (parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == child)
                    return conditional.Expression;
            }

            return null;
        }

        static bool Fits(IMethodSymbol method, ITypeSymbol receiverType, InvocationExpressionSyntax invocation, SimpleNameSyntax name, SemanticModel model)
        {
            // An extension method only takes a receiver it converts to by identity, reference or boxing conversion,
            // which ReduceExtensionMethod checks. A static call of the method at the same position then checks the
            // remaining arguments and any written type arguments.
            var reduced = method.ReduceExtensionMethod(receiverType);
            if (reduced == null)
                return false;

            // A receiver type that cannot be written in C#, such as one holding an anonymous type, leaves no static
            // call to bind, so the arguments are checked against the method's parameters instead.
            if (!CanBeWritten(receiverType))
                return TakesArguments(reduced, invocation.ArgumentList, model);

            // The receiver goes in as an element of an array of its type. Its own text may not be a valid argument (a
            // member binding in a ?. chain, or a nullable value the call unwraps), and default(T) can be a constant,
            // which converts to types the receiver does not, such as 0 to an enum.
            var receiverArgument = $"default({receiverType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}[])[0]";
            var typeArguments = name is GenericNameSyntax generic ? generic.TypeArgumentList.ToString() : "";
            var arguments = new[] { receiverArgument }.Concat(invocation.ArgumentList.Arguments.Select(a => a.ToString()));
            var call = SyntaxFactory.ParseExpression(
                $"{method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{method.Name}{typeArguments}({string.Join(", ", arguments)})");
            var info = model.GetSpeculativeSymbolInfo(invocation.SpanStart, call, SpeculativeBindingOption.BindAsExpression);
            if (info.Symbol is IMethodSymbol bound)
                return SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, method.OriginalDefinition);

            // Binding fails the same way when an overload of the method ties with it as when nothing fits, so the
            // arguments are then checked against the method's own parameters.
            var isCandidate = info.CandidateSymbols.OfType<IMethodSymbol>().Any(candidate => SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, method.OriginalDefinition));
            return isCandidate && TakesArguments(reduced, invocation.ArgumentList, model);
        }

        static bool CanBeWritten(ITypeSymbol type)
        {
            switch (type)
            {
                case IArrayTypeSymbol array:
                    return CanBeWritten(array.ElementType);
                case IPointerTypeSymbol _:
                    return false;
                case INamedTypeSymbol named:
                    return !named.IsAnonymousType && named.TypeKind != TypeKind.Error && named.TypeArguments.All(CanBeWritten)
                           && (named.ContainingType == null || CanBeWritten(named.ContainingType));
                default:
                    return type.TypeKind != TypeKind.Error;
            }
        }

        static bool TakesArguments(IMethodSymbol reduced, ArgumentListSyntax arguments, SemanticModel model)
        {
            // Covers a call with positional arguments to a method whose type arguments the receiver settles and that
            // has no params array, and treats every other call as not taking them.
            if (reduced.TypeArguments.Any(t => t.TypeKind == TypeKind.TypeParameter))
                return false;
            if (reduced.Parameters.Any(p => p.IsParams) || arguments.Arguments.Any(a => a.NameColon != null))
                return false;
            if (arguments.Arguments.Count > reduced.Parameters.Length || reduced.Parameters.Skip(arguments.Arguments.Count).Any(p => !p.IsOptional))
                return false;

            for (var index = 0; index < arguments.Arguments.Count; index++)
            {
                var argument = arguments.Arguments[index];
                var parameter = reduced.Parameters[index];
                var refKind = argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) ? RefKind.Ref
                    : argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) ? RefKind.Out
                    : RefKind.None;
                if (refKind != parameter.RefKind)
                    return false;
                var conversion = model.ClassifyConversion(argument.Expression, parameter.Type);
                if (refKind == RefKind.None ? !conversion.IsImplicit : !conversion.IsIdentity)
                    return false;
            }

            return true;
        }

        static bool IsBeaten(IMethodSymbol competitor, IMethodSymbol called, ITypeSymbol receiverType, ArgumentListSyntax arguments, SemanticModel model)
        {
            // Overload resolution keeps the called method when each of its parameter types is the same as, or converts
            // implicitly to, the competitor's, and at least one is more specific. It compares only the parameters the
            // call passes an argument to, so a call that leaves parameters out, names its arguments or may use a params
            // array is not compared, and counts as not beaten. So are generic methods.
            if (competitor == null || competitor.IsGenericMethod || called.IsGenericMethod)
                return false;
            if (competitor.Parameters.Length != called.Parameters.Length || arguments.Arguments.Count != called.Parameters.Length)
                return false;
            if (arguments.Arguments.Any(a => a.NameColon != null) || called.Parameters.Concat(competitor.Parameters).Any(p => p.IsParams))
                return false;

            var calledTypes = new[] { called.ReceiverType }.Concat(called.Parameters.Select(p => p.Type)).ToList();
            var competitorTypes = new[] { competitor.ReceiverType }.Concat(competitor.Parameters.Select(p => p.Type)).ToList();
            var calledBetterSomewhere = false;
            for (var index = 0; index < calledTypes.Count; index++)
            {
                if (SymbolEqualityComparer.Default.Equals(calledTypes[index], competitorTypes[index]))
                    continue;
                // A parameter the argument matches exactly beats one it only converts to, whatever the two types are.
                var calledExact = MatchesExactly(index, calledTypes[index], receiverType, arguments, model);
                var competitorExact = MatchesExactly(index, competitorTypes[index], receiverType, arguments, model);
                if (calledExact != competitorExact)
                {
                    if (competitorExact)
                        return false;
                    calledBetterSomewhere = true;
                    continue;
                }

                var calledToCompetitor = model.Compilation.ClassifyConversion(calledTypes[index], competitorTypes[index]).IsImplicit;
                var competitorToCalled = model.Compilation.ClassifyConversion(competitorTypes[index], calledTypes[index]).IsImplicit;
                if (calledToCompetitor && !competitorToCalled)
                    calledBetterSomewhere = true;
                else
                    return false;
            }

            return calledBetterSomewhere;
        }

        static bool MatchesExactly(int index, ITypeSymbol type, ITypeSymbol receiverType, ArgumentListSyntax arguments, SemanticModel model)
        {
            // Index 0 is the receiver, and the arguments follow it.
            if (index == 0)
                return SymbolEqualityComparer.Default.Equals(receiverType, type);
            return model.ClassifyConversion(arguments.Arguments[index - 1].Expression, type).IsIdentity;
        }

        static bool IsFoundBeforeTopLevelUsings(SyntaxNode node, INamedTypeSymbol calledType, SemanticModel model, CancellationToken cancellationToken)
        {
            // The global namespace is searched for extension methods before the top-level usings.
            if (calledType.ContainingNamespace.IsGlobalNamespace)
                return true;

            var calledNamespace = calledType.ContainingNamespace.ToDisplayString();
            foreach (var declaration in node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is INamespaceSymbol declared)
                {
                    for (var ns = declared; ns != null && !ns.IsGlobalNamespace; ns = ns.ContainingNamespace)
                    {
                        if (ns.ToDisplayString() == calledNamespace)
                            return true;
                    }
                }

                foreach (var directive in declaration.Usings)
                {
                    if (directive.Alias != null)
                        continue;
                    var imported = model.GetSymbolInfo(directive.Name, cancellationToken).Symbol;
                    if (directive.StaticKeyword.IsKind(SyntaxKind.None))
                    {
                        if (imported is INamespaceSymbol ns && ns.ToDisplayString() == calledNamespace)
                            return true;
                    }
                    else if (imported is INamedTypeSymbol type && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, calledType.OriginalDefinition))
                        return true;
                }
            }

            return false;
        }
    }
}
