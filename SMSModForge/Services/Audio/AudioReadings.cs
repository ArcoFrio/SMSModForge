using System;
using System.Collections.Generic;

namespace SMSModForge.Services.Audio;

/// <summary>
/// Recordings already read, the last used kept up to a size (2.1.0). They were kept by number, 64 of them: read out, a
/// five-minute track is about 100 MB, so a pack with many tracks could fill the PC's memory. The newest stays even when
/// it alone is larger than the room: it is the one on the strip.
/// </summary>
public sealed class AudioReadings
{
    private readonly long _room;
    private readonly LinkedList<(string Id, AudioData Data)> _kept = new();   // the last used last
    private readonly Dictionary<string, LinkedListNode<(string Id, AudioData Data)>> _byId = new(StringComparer.OrdinalIgnoreCase);

    public AudioReadings(long room) => _room = room;

    /// <summary>What is kept now, in bytes.</summary>
    public long Bytes { get; private set; }

    public static long SizeOf(AudioData data) => (long)data.ChannelCount * data.Frames * sizeof(float);

    public AudioData? Find(string id)
    {
        lock (_kept)
        {
            if (!_byId.TryGetValue(id, out var node)) return null;
            _kept.Remove(node);
            _kept.AddLast(node);
            return node.Value.Data;
        }
    }

    public void Keep(string id, AudioData data)
    {
        lock (_kept)
        {
            if (_byId.TryGetValue(id, out var known)) Drop(known);
            _byId[id] = _kept.AddLast((id, data));
            Bytes += SizeOf(data);
            while (Bytes > _room && _kept.Count > 1) Drop(_kept.First!);
        }
    }

    private void Drop(LinkedListNode<(string Id, AudioData Data)> node)
    {
        _kept.Remove(node);
        _byId.Remove(node.Value.Id);
        Bytes -= SizeOf(node.Value.Data);
    }
}
