using MessagePack;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Models;

[MessagePackObject]
public class SerializedSectorInfos
{
    [Key(0)]
    public string GameVersion { get; set; }
    [Key(1)]
    public uint DatabaseVersion { get; set; }
    [Key(2)]
    public List<KeyValuePair<ResourcePath, VSSectorInfo>> SectorInfos { get; set; }
}