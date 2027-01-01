namespace SharpCorePDF.Tests;

/// <summary>
/// The large-file allocation tests measure process-wide managed allocation and walk large logical streams;
/// running them without parallel test collections keeps those measurements and pools stable.
/// </summary>
[CollectionDefinition("LargeFileAllocation", DisableParallelization = true)]
public sealed class LargeFileAllocationGroup
{
}
