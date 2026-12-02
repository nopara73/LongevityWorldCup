using namespace System.Reflection.Metadata
using namespace System.Reflection.PortableExecutable

param([Parameter(Mandatory)][string] $AssemblyPath)

$ErrorActionPreference = 'Stop'
$collections = [System.Collections.Hashtable]::new([StringComparer]::Ordinal)
$assembly = [PEReader]::new([IO.File]::OpenRead((Resolve-Path -LiteralPath $AssemblyPath).Path))
try {
    # Read the compiled xUnit attributes without loading the test host or its dependencies.
    $metadata = [PEReaderExtensions]::GetMetadataReader($assembly)
    foreach ($typeHandle in $metadata.TypeDefinitions) {
        $type = $metadata.GetTypeDefinition($typeHandle)
        foreach ($attributeHandle in $type.GetCustomAttributes()) {
            $attribute = $metadata.GetCustomAttribute($attributeHandle)
            if ($attribute.Constructor.Kind -ne 'MemberReference') { continue }
            $constructor = $metadata.GetMemberReference([MemberReferenceHandle]$attribute.Constructor)
            if ($constructor.Parent.Kind -ne 'TypeReference') { continue }
            $attributeType = $metadata.GetTypeReference([TypeReferenceHandle]$constructor.Parent)
            if (!$metadata.StringComparer.Equals($attributeType.Name, 'CollectionAttribute') -or
                !$metadata.StringComparer.Equals($attributeType.Namespace, 'Xunit')) { continue }

            $value = $metadata.GetBlobReader($attribute.Value)
            if ($value.ReadUInt16() -ne 1) { throw 'Invalid xUnit collection attribute' }
            $name = $metadata.GetString($type.Name)
            $outer = $type
            while (!$outer.GetDeclaringType().IsNil) {
                $outer = $metadata.GetTypeDefinition($outer.GetDeclaringType())
                $name = $metadata.GetString($outer.Name) + '+' + $name
            }
            $namespace = $metadata.GetString($outer.Namespace)
            if ($namespace) { $name = "$namespace.$name" }
            $collections[$name] = $value.ReadSerializedString()
            break
        }
    }
    ConvertTo-Json -InputObject $collections -Compress
} finally {
    $assembly.Dispose()
}
