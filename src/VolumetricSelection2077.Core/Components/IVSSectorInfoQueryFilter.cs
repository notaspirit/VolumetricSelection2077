using VolumetricSelection2077.Core.Models;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Components;

public interface IVSSectorInfoQueryFilter
{
    bool Required { get; set; }
    bool Filter(VSSectorInfo sectorInfo, ResourcePath name);
}