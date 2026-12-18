using VolumetricSelection2077.Core.Models;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Services;

/// <summary>
/// Provides access to game archives and the resources and PhysX collision meshes stored within them.
/// </summary>
public interface IGameFileService
{
    Task<Result<VSMesh>> GetPhysXMesh(ulong sectorHash, ulong actorHash);

    Result GetResource(ResourcePath path, Type type);

    Result<T> GetResource<T>(ResourcePath path);
}
