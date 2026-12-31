// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

namespace Cosmos.Build.API.Attributes;

/// <summary>Places a static field or auto-property's backing field at the address of a native data or linker symbol.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class NativeSymbolAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
