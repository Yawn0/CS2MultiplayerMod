using System;
using System.Collections.Generic;
using NUnit.Framework;
using CS2MultiplayerMod.Core.Protocol;
using CS2MultiplayerMod.Core.Protocol.Messages;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class IncrementalDeltaSyncMessageTests
    {
        [Test]
        public void WriteAndRead_RoundTrip_PreservesAllChannelPayloads()
        {
            // Arrange: Build a Strategy 5 Fast-Path message containing 3 channel payloads
            var expectedChannels = new List<IncrementalDeltaSyncMessage.ChannelPayload>
            {
                new IncrementalDeltaSyncMessage.ChannelPayload(1, new byte[] { 0x10, 0x20, 0x30, 0x40 }), // Money Channel
                new IncrementalDeltaSyncMessage.ChannelPayload(2, new byte[] { 0xAA, 0xBB }),             // Population Channel
                new IncrementalDeltaSyncMessage.ChannelPayload(10, new byte[] { 0x01, 0x02, 0x03 })         // Tax Channel
            };
            var originalMessage = new IncrementalDeltaSyncMessage(expectedChannels);

            // Act: Serialize to byte array and deserialize back
            var writer = new NetworkWriter();
            originalMessage.Write(writer);
            byte[] encodedBytes = writer.ToArray();

            var reader = new NetworkReader(encodedBytes);
            var deserializedMessage = new IncrementalDeltaSyncMessage();
            deserializedMessage.Read(reader);

            // Assert: Verify channel count and data integrity
            Assert.AreEqual(MessageType.IncrementalDeltaSync, originalMessage.Type);
            Assert.AreEqual(3, deserializedMessage.Channels.Count);

            Assert.AreEqual(1, deserializedMessage.Channels[0].ChannelId);
            CollectionAssert.AreEqual(new byte[] { 0x10, 0x20, 0x30, 0x40 }, deserializedMessage.Channels[0].Data);

            Assert.AreEqual(2, deserializedMessage.Channels[1].ChannelId);
            CollectionAssert.AreEqual(new byte[] { 0xAA, 0xBB }, deserializedMessage.Channels[1].Data);

            Assert.AreEqual(10, deserializedMessage.Channels[2].ChannelId);
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x02, 0x03 }, deserializedMessage.Channels[2].Data);
        }

        [Test]
        public void Read_InvalidChannelCount_ThrowsProtocolException()
        {
            // Arrange: Craft a corrupted packet claiming 500 channels (> 256 max allowed)
            var writer = new NetworkWriter();
            writer.WriteInt(500); // Invalid count

            var reader = new NetworkReader(writer.ToArray());
            var message = new IncrementalDeltaSyncMessage();

            // Act & Assert: Expect ProtocolException security defense
            Assert.Throws<ProtocolException>(() => message.Read(reader));
        }

        [Test]
        public void Read_InvalidPayloadLength_ThrowsProtocolException()
        {
            // Arrange: Craft a corrupted packet claiming a 2 MB channel payload (> 1 MB cap)
            var writer = new NetworkWriter();
            writer.WriteInt(1);           // 1 channel
            writer.WriteByte(1);          // Channel ID 1
            writer.WriteInt(2 * 1024 * 1024); // 2 MB payload length (over limit)

            var reader = new NetworkReader(writer.ToArray());
            var message = new IncrementalDeltaSyncMessage();

            // Act & Assert: Expect ProtocolException security defense
            Assert.Throws<ProtocolException>(() => message.Read(reader));
        }
    }
}
