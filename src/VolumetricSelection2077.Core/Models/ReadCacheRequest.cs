using VolumetricSelection2077.Core.Enums;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.Models;

public class ReadCacheRequest
{
    public CacheDatabase Database { get; set; }
    public ResourcePath Key { get; set; }
    public ReadCacheRequest(ResourcePath key, CacheDatabase database = CacheDatabase.Vanilla)
    {
        Key = key;
        Database = database;
    }
}