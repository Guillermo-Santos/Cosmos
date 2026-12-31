// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Cosmos.Build.Ilc.Tasks;

/// <summary>
/// Give each bound static its own FieldRVA relocation before NativeAOT groups ordinary
/// statics by type. LLD replaces the placeholder's address with the native address.
/// </summary>
public sealed class PrepareNativeFields : Microsoft.Build.Utilities.Task
{
    private const string Symbol = "Cosmos.Build.API.Attributes.NativeSymbolAttribute";
    private const string Address = "Cosmos.Build.API.Attributes.NativeAddressAttribute";

    [Required] public ITaskItem[] Inputs { get; set; } = [];
    [Required] public string OutputDirectory { get; set; } = "";
    [Required] public string DotNetVersion { get; set; } = "";
    [Output] public ITaskItem[] Prepared { get; private set; } = [];
    [Output] public string[] LinkerArguments { get; private set; } = [];

    public override bool Execute()
    {
        if (DotNetVersion is not ("10.0" or "11.0"))
        {
            Log.LogError($"Unknown NativeAOT field naming convention for .NET {DotNetVersion}.");
            return false;
        }

        var bindings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var resolver = new DefaultAssemblyResolver();
        foreach (string directory in Inputs.Select(i => Path.GetDirectoryName(i.GetMetadata("FullPath"))).Distinct())
        {
            resolver.AddSearchDirectory(directory);
        }

        try
        {
            Directory.CreateDirectory(OutputDirectory);
            string version = $"{DotNetVersion}:{GetType().Module.ModuleVersionId}:{typeof(ModuleDefinition).Module.ModuleVersionId}";
            using var sha = SHA256.Create();
            int hits = 0;
            Prepared = new ITaskItem[Inputs.Length];
            for (int i = 0; i < Inputs.Length; i++)
            {
                ITaskItem input = Inputs[i];
                string path = input.GetMetadata("FullPath");
                string output = Path.Combine(OutputDirectory, Path.GetFileName(path));
                string key = version + ":" + FileHash(sha, path);
                string[] record = LoadOrPrepare(path, output, key, sha, resolver, out bool reused);
                if (reused)
                {
                    hits++;
                }

                // Rebuild the full set from live inputs, including collisions between hits and misses.
                foreach (string line in record.Skip(1))
                {
                    int separator = line.IndexOf('=');
                    string name = line.Substring(0, separator);
                    if (bindings.ContainsKey(name))
                    {
                        throw new InvalidDataException($"Ambiguous NativeAOT symbol {name} in {path}.");
                    }
                    bindings.Add(name, line.Substring(separator + 1));
                }
                Prepared[i] = record.Length == 1 ? input : new TaskItem(input) { ItemSpec = output };
            }
            if (hits > 0)
            {
                Log.LogMessage(MessageImportance.High, "Native field cache hits: {0}/{1} assemblies", hits, Inputs.Length);
            }
            LinkerArguments = bindings.Select(b => $"--defsym={b.Key}={b.Value}").ToArray();
            return true;
        }
        catch (Exception ex)
        {
            Log.LogErrorFromException(ex);
            return false;
        }
    }

    private string[] LoadOrPrepare(string path, string output, string key, HashAlgorithm sha,
        IAssemblyResolver resolver, out bool reused)
    {
        string cache = output + ".cache";
        string[] record = File.Exists(cache) ? File.ReadAllLines(cache) : [];
        reused = record.Length != 0 && record[0] == Fingerprint(sha, key, path, output, record);
        if (reused)
        {
            return record;
        }

        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        Prepare(path, output, resolver, bindings);
        // Only validated C identifiers and hexadecimal addresses reach this format.
        record = new[] { "" }.Concat(bindings.Select(b => $"{b.Key}={b.Value}")).ToArray();
        record[0] = Fingerprint(sha, key, path, output, record);
        File.WriteAllLines(cache, record);
        return record;
    }

    private static string FileHash(HashAlgorithm sha, string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToBase64String(sha.ComputeHash(stream));
    }

    // A one-line record is a negative lookup. Bound records also cover the aliases,
    // prepared assembly and both PDBs, so partial writes and missing files are misses.
    private static string Fingerprint(HashAlgorithm sha, string key, string path, string output, string[] record)
    {
        if (record.Length == 1)
        {
            return key;
        }

        string OptionalHash(string file) => File.Exists(file) ? FileHash(sha, file) : "-";
        string content = string.Join("\n", key, OptionalHash(Path.ChangeExtension(path, ".pdb")),
            OptionalHash(output), OptionalHash(Path.ChangeExtension(output, ".pdb")),
            string.Join("\n", record.Skip(1)));
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(content)));
    }

    private static bool IsBinding(CustomAttribute attribute) => attribute.AttributeType.FullName is Symbol or Address;

    private static bool IsGenerated(ICustomAttributeProvider member) =>
        member.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

    private static Dictionary<FieldDefinition, CustomAttribute> PropertyBindings(TypeDefinition type)
    {
        var bindings = new Dictionary<FieldDefinition, CustomAttribute>();
        foreach (var property in type.Properties)
        {
            if (!property.HasCustomAttributes)
            {
                continue;
            }

            foreach (var attribute in property.CustomAttributes.Where(IsBinding))
            {
                var field = type.Fields.FirstOrDefault(f => f.Name == $"<{property.Name}>k__BackingField");
                if (field == null || !field.IsStatic || !IsGenerated(field) ||
                    property.GetMethod == null || !IsGenerated(property.GetMethod) ||
                    (property.SetMethod != null && !IsGenerated(property.SetMethod)))
                {
                    throw new InvalidDataException($"{property.FullName} requires a static auto-property with a getter.");
                }

                if (bindings.ContainsKey(field) || field.CustomAttributes.Any(IsBinding))
                {
                    throw new InvalidDataException($"{property.FullName} requires exactly one native binding across the property and its backing field.");
                }
                bindings.Add(field, attribute);
            }
        }
        return bindings;
    }

    private void Prepare(string path, string output, IAssemblyResolver resolver, IDictionary<string, string> bindings)
    {
        using var module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
        if (!module.GetTypeReferences().Any(t => t.FullName is Symbol or Address))
        {
            return;
        }

        foreach (var type in module.GetTypes())
        {
            var properties = PropertyBindings(type);
            foreach (var field in type.Fields)
            {
                if (!field.HasCustomAttributes)
                {
                    continue;
                }

                var attributes = properties.TryGetValue(field, out var binding)
                    ? new[] { binding }
                    : field.CustomAttributes.Where(IsBinding).ToArray();
                if (attributes.Length == 0)
                {
                    continue;
                }

                // A getter-only auto-property has an initonly backing field. Native storage
                // can change externally, so prevent ILC from folding reads of the placeholder.
                // Only the private ILC copy changes. No setter is added to the property.
                if (field.IsInitOnly && IsGenerated(field) && type.Properties.Any(p =>
                    p.SetMethod == null && p.GetMethod != null && IsGenerated(p.GetMethod) &&
                    field.Name == $"<{p.Name}>k__BackingField"))
                {
                    field.IsInitOnly = false;
                }

                if (attributes.Length != 1 || !field.IsStatic || field.IsLiteral || field.IsInitOnly ||
                    field.RVA != 0 || type.HasGenericParameters || type.Methods.Any(m => m.IsConstructor && m.IsStatic) ||
                    field.CustomAttributes.Any(a => a.AttributeType.FullName == "System.ThreadStaticAttribute"))
                {
                    throw new InvalidDataException($"{field.FullName} requires one native binding on a mutable static field in a non-generic type without a static constructor or field initializers.");
                }

                var attribute = attributes[0];
                object value = attribute.ConstructorArguments.Single().Value;
                string target = attribute.AttributeType.FullName == Address ? $"0x{(ulong)value:x}" : (string)value ?? "";
                if (attribute.AttributeType.FullName == Symbol && !Regex.IsMatch(target, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
                {
                    throw new InvalidDataException($"Invalid native symbol for {field.FullName}.");
                }

                // NativeAotNameMangler.GetMangledFieldName added the field marker in .NET 11.
                // LLD accepts aliases for nonexistent names, leaving the RVA data unbound.
                string separator = DotNetVersion == "10.0" ? "__" : "__f_";
                string assembly = module.Assembly.Name.Name;
                if (assembly.StartsWith("System.Private.", StringComparison.Ordinal))
                {
                    assembly = "S.P." + assembly.Substring("System.Private.".Length);
                }
                // C# names auto-property storage <Name>k__BackingField.
                string fieldName = field.Name.Replace('<', '_').Replace('>', '_');
                string name = $"{assembly}_{type.FullName}{separator}{fieldName}".Replace('.', '_').Replace('/', '_');
                if (!Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z") || bindings.ContainsKey(name))
                {
                    throw new InvalidDataException($"Unsupported or ambiguous NativeAOT symbol for {field.FullName} ({name}).");
                }

                bindings.Add(name, target);
                // Cosmos targets 64-bit kernels. Never put a managed reference in RVA data.
                TypeReference storage = field.FieldType;
                if (storage is RequiredModifierType modifier && modifier.ModifierType.FullName == "System.Runtime.CompilerServices.IsVolatile")
                {
                    storage = modifier.ElementType;
                }

                int size = storage.MetadataType switch
                {
                    MetadataType.Boolean or MetadataType.Byte or MetadataType.SByte => 1,
                    MetadataType.Char or MetadataType.Int16 or MetadataType.UInt16 => 2,
                    MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Single => 4,
                    MetadataType.Int64 or MetadataType.UInt64 or MetadataType.Double or
                        MetadataType.IntPtr or MetadataType.UIntPtr or MetadataType.Pointer => 8,
                    _ => throw new InvalidDataException($"{field.FullName} requires a primitive numeric, boolean, character or pointer type.")
                };
                field.InitialValue = new byte[size];
            }
        }

        if (bindings.Count == 0)
        {
            return;
        }

        if (File.Exists(Path.ChangeExtension(path, ".pdb")))
        {
            // A framework switch can leave a PDB from the previous assembly in the staging directory.
            var reader = new DefaultSymbolReaderProvider(false).GetSymbolReader(module, path);
            if (reader != null)
            {
                module.ReadSymbols(reader, false);
            }
        }
        if (!module.HasSymbols)
        {
            File.Delete(Path.ChangeExtension(output, ".pdb"));
        }
        module.Write(output, new WriterParameters { WriteSymbols = module.HasSymbols, Timestamp = 0 });
    }
}
