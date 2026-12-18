using VolumetricSelection2077.Core.Models;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Services;

public interface IWorldQueryService
{
    Task<Result<AxlRemovalFile>> QueryWorldData(VSQuery query, IProgressService? progressService = null, bool verbose = false);
    Task<Result<AxlRemovalSector>> QuerySector(ResourcePath sectorPath, VSQuery query, bool verbose = false);
}