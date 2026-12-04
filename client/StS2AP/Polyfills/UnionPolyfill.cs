#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

// C# 15 union declarations need these two types, which ship with the .NET 11 runtime. The game
// runs .NET 9, so each assembly that declares or matches unions compiles its own copy. They are
// internal so that copies in different assemblies (this mod's or other mods') never conflict.

/// <summary>Marks a class or struct as a union type.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
internal class UnionAttribute : Attribute;

/// <summary>Gives access to a union's current case value.</summary>
internal interface IUnion
{
    /// <summary>The value of the union, or null for a default instance.</summary>
    object? Value { get; }
}
#endif
