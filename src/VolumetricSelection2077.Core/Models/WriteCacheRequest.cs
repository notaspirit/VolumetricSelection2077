using VolumetricSelection2077.Core.Enums;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Models;

public class WriteCacheRequest
{
    public CacheDatabase Database { get; set; }
    public ResourcePath Key { get; set; }
    public byte[] Data { get; set; }
    public WriteCacheRequest(ResourcePath key, byte[] data, CacheDatabase database = CacheDatabase.Vanilla)
    {
        Key = key;
        Data = data;
        Database = database;
    }
}