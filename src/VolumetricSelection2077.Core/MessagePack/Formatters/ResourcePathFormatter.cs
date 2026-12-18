using MessagePack;
using MessagePack.Formatters;
using WolvenKit.RED4.Types;

namespace VolumetricSelection2077.Core.MessagePack.Formatters;

public class ResourcePathFormatter : IMessagePackFormatter<ResourcePath>
{
    public void Serialize(ref MessagePackWriter writer, ResourcePath value, MessagePackSerializerOptions options)
    {
        writer.Write(value.GetRedHash());
    }

    public ResourcePath Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        return (ResourcePath)reader.ReadUInt64();
    }
}
