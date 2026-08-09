using NUnit.Framework;
using CS2MultiplayerMod.Core.Protocol;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class NetworkWriterReaderTests
    {
        [Test]
        public void WriteAndRead_Primitives_PreservesDataIntegrity()
        {
            // Arrange
            var writer = new NetworkWriter();
            writer.WriteByte(42);
            writer.WriteInt(123456);
            writer.WriteFloat(3.14159f);
            writer.WriteBool(true);

            // Act
            byte[] buffer = writer.ToArray();
            var reader = new NetworkReader(buffer);

            // Assert
            Assert.AreEqual(42, reader.ReadByte());
            Assert.AreEqual(123456, reader.ReadInt());
            Assert.AreEqual(3.14159f, reader.ReadFloat(), 0.00001f);
            Assert.IsTrue(reader.ReadBool());
        }

        [Test]
        public void WriteAndRead_FloatArray_PreservesCoordinates()
        {
            // Arrange: Simulate player camera/cursor coordinates (X, Y, Z, EyeX, EyeY, EyeZ, Yaw)
            float x = 125.5f, y = 45.2f, z = -890.1f;
            var writer = new NetworkWriter();
            writer.WriteFloat(x);
            writer.WriteFloat(y);
            writer.WriteFloat(z);

            // Act
            var reader = new NetworkReader(writer.ToArray());

            // Assert
            Assert.AreEqual(x, reader.ReadFloat(), 0.001f);
            Assert.AreEqual(y, reader.ReadFloat(), 0.001f);
            Assert.AreEqual(z, reader.ReadFloat(), 0.001f);
        }
    }
}
