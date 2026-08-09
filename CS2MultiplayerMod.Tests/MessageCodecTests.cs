using System.Collections.Generic;
using NUnit.Framework;
using CS2MultiplayerMod.Core.Protocol;
using CS2MultiplayerMod.Core.Protocol.Messages;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class MessageCodecTests
    {
        private MessageCodec _codec;

        [SetUp]
        public void SetUp()
        {
            _codec = MessageCodec.CreateDefault();
        }

        [Test]
        public void EncodeAndDecode_IncrementalDeltaSync_Succeeds()
        {
            // Arrange: Create a delta sync message
            var channels = new List<IncrementalDeltaSyncMessage.ChannelPayload>
            {
                new IncrementalDeltaSyncMessage.ChannelPayload(5, new byte[] { 0x01, 0x02, 0x03, 0x04 })
            };
            var original = new IncrementalDeltaSyncMessage(channels);

            // Act: Encode to wire format and decode back
            byte[] wirePayload = _codec.Encode(original);
            INetMessage decodedMessage = _codec.Decode(wirePayload);

            // Assert: Type and payload match
            Assert.IsInstanceOf<IncrementalDeltaSyncMessage>(decodedMessage);
            var delta = (IncrementalDeltaSyncMessage)decodedMessage;
            Assert.AreEqual(MessageType.IncrementalDeltaSync, delta.Type);
            Assert.AreEqual(1, delta.Channels.Count);
            Assert.AreEqual(5, delta.Channels[0].ChannelId);
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x02, 0x03, 0x04 }, delta.Channels[0].Data);
        }

        [Test]
        public void Decode_UnknownMessageType_ThrowsProtocolException()
        {
            // Arrange: Wire payload with unknown message type 255
            byte[] invalidPayload = new byte[] { 255, 0x00, 0x00 };

            // Act & Assert: Expect protocol error
            Assert.Throws<ProtocolException>(() => _codec.Decode(invalidPayload));
        }
    }
}
