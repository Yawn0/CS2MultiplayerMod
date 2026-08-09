using System;
using System.Collections.Generic;

namespace CS2MultiplayerMod.Core.Protocol.Messages
{
    /// <summary>
    /// Strategy 5 Fast-Path Message: Bundles live state captures across all 15 state channels
    /// into a single lightweight payload. Allows clients to resync state in-memory
    /// instantaneously (sub-10ms) without saving, transferring, or reloading a 130MB .cok map file.
    /// </summary>
    public sealed class IncrementalDeltaSyncMessage : INetMessage
    {
        public struct ChannelPayload
        {
            public byte ChannelId;
            public byte[] Data;

            public ChannelPayload(byte channelId, byte[] data)
            {
                ChannelId = channelId;
                Data = data ?? Array.Empty<byte>();
            }
        }

        public List<ChannelPayload> Channels { get; set; }

        public IncrementalDeltaSyncMessage()
        {
            Channels = new List<ChannelPayload>();
        }

        public IncrementalDeltaSyncMessage(List<ChannelPayload> channels)
        {
            Channels = channels ?? new List<ChannelPayload>();
        }

        public MessageType Type => MessageType.IncrementalDeltaSync;

        public void Write(NetworkWriter writer)
        {
            int count = Channels != null ? Channels.Count : 0;
            writer.WriteInt(count);

            for (int i = 0; i < count; i++)
            {
                var channel = Channels[i];
                writer.WriteByte(channel.ChannelId);
                byte[] data = channel.Data;
                int len = data != null ? data.Length : 0;
                writer.WriteInt(len);
                if (len > 0)
                {
                    writer.WriteBytes(data, 0, len);
                }
            }
        }

        public void Read(NetworkReader reader)
        {
            int count = reader.ReadInt();
            if (count < 0 || count > 256)
                throw new ProtocolException("Invalid channel count in IncrementalDeltaSyncMessage: " + count);

            Channels = new List<ChannelPayload>(count);

            for (int i = 0; i < count; i++)
            {
                byte channelId = reader.ReadByte();
                int len = reader.ReadInt();
                if (len < 0 || len > 1024 * 1024)
                    throw new ProtocolException("Invalid payload length in IncrementalDeltaSyncMessage: " + len);

                byte[] data = len > 0 ? reader.ReadBytes(len) : Array.Empty<byte>();
                Channels.Add(new ChannelPayload(channelId, data));
            }
        }
    }
}
