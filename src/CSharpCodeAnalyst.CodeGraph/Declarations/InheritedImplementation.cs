namespace CSharpCodeAnalyst.CodeGraph.Declarations;

/// <summary>
///     An inherited member that satisfies an interface member of a derived type, although its own type does
///     not implement the interface - see <see cref="ExternalContractStore.InheritedImplementations" />.
/// </summary>
/// <param name="MemberId">The member declared in the base class (<c>Base.Run</c>).</param>
/// <param name="ContractMemberId">The interface member it satisfies (<c>IRun.Run</c>).</param>
/// <param name="ImplementingTypeId">
///     The type that brings the two together (<c>Derived</c>): it inherits the member and implements the
///     interface. Without it nothing connects them.
/// </param>
public sealed record InheritedImplementation(string MemberId, string ContractMemberId, string ImplementingTypeId);
