// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

namespace Cosmos.Build.API.Attributes;

/// <summary>Places a static field or auto-property's backing field at a fixed virtual address in the kernel's address space.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class NativeAddressAttribute(ulong address) : Attribute
{
    public ulong Address { get; } = address;
}
