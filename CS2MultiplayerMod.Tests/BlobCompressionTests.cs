using System;
using System.IO;
using NUnit.Framework;
using CS2MultiplayerMod.Core.Protocol;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class BlobCompressionTests
    {
        [Test]
        public void IsCompressed_NullOrEmpty_ReturnsFalse()
        {
            Assert.IsFalse(BlobCompression.IsCompressed(null));
            Assert.IsFalse(BlobCompression.IsCompressed(new byte[0]));
            Assert.IsFalse(BlobCompression.IsCompressed(new byte[] { 0x1F }));
        }

        [Test]
        public void IsCompressed_Raw_ReturnsFalse()
        {
            var raw = new byte[] { 0x00, 0x01, 0x02, 0x03 };
            Assert.IsFalse(BlobCompression.IsCompressed(raw));
        }

        [Test]
        public void IsCompressed_GZipMagic_ReturnsTrue()
        {
            var gz = new byte[] { 0x1F, 0x8B, 0x08, 0x00 };
            Assert.IsTrue(BlobCompression.IsCompressed(gz));
        }

        [Test]
        public void Compress_SmallUnderThreshold_ReturnsSameReference()
        {
            var small = new byte[1024];
            new Random(1).NextBytes(small);
            var compressed = BlobCompression.Compress(small);
            // Under 4KB min, should return same array (no compression attempt)
            Assert.AreSame(small, compressed);
        }

        [Test]
        public void CompressAndDecompress_RoundTrip_RestoresOriginal()
        {
            var raw = new byte[64 * 1024];
            // Compressible pattern: repeating text
            for (int i = 0; i < raw.Length; i++) raw[i] = (byte)('A' + (i % 26));
            var compressed = BlobCompression.Compress(raw);
            Assert.IsNotNull(compressed);
            Assert.IsTrue(BlobCompression.IsCompressed(compressed));
            Assert.Less(compressed.Length, raw.Length, "Compressible data should shrink");

            var decompressed = BlobCompression.Decompress(compressed, 256 * 1024 * 1024);
            CollectionAssert.AreEqual(raw, decompressed);
        }

        [Test]
        public void Compress_Incompressible_ReturnsRawOrSmaller()
        {
            var raw = new byte[32 * 1024];
            new Random(42).NextBytes(raw); // random ~ incompressible
            var compressed = BlobCompression.Compress(raw);
            Assert.IsNotNull(compressed);
            // For incompressible, Compress may return raw (same ref) if enlarged
            if (!ReferenceEquals(raw, compressed))
                Assert.LessOrEqual(compressed.Length, raw.Length + 100); // allow small overhead
        }

        [Test]
        public void Decompress_RawPassthrough_ReturnsSame()
        {
            var raw = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            var result = BlobCompression.Decompress(raw, 256 * 1024 * 1024);
            Assert.AreSame(raw, result);
        }

        [Test]
        public void Decompress_Truncated_ThrowsOrCorrupts()
        {
            var raw = new byte[16 * 1024];
            for (int i = 0; i < raw.Length; i++) raw[i] = (byte)i;
            var compressed = BlobCompression.Compress(raw);
            Assert.IsTrue(BlobCompression.IsCompressed(compressed));
            // Truncate to an invalid GZip (keep header but cut payload)
            var truncated = new byte[10];
            Array.Copy(compressed, truncated, truncated.Length);
            try
            {
                var result = BlobCompression.Decompress(truncated, 256 * 1024 * 1024);
                // If no exception, result must be corrupt (not equal to raw)
                Assert.IsTrue(result == null || !AreEqual(raw, result), "Truncated GZip should not decompress to original");
            }
            catch (InvalidDataException)
            {
                Assert.Pass("Truncated correctly threw InvalidDataException");
            }
        }

        private static bool AreEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null) return false;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        [Test]
        public void Decompress_Oversize_Throws()
        {
            var raw = new byte[8 * 1024];
            for (int i = 0; i < raw.Length; i++) raw[i] = (byte)'X';
            var compressed = BlobCompression.Compress(raw);
            // Set cap smaller than raw
            Assert.Throws<InvalidDataException>(() => BlobCompression.Decompress(compressed, 1024));
        }

        [Test]
        public void Decompress_Null_ReturnsNull()
        {
            Assert.IsNull(BlobCompression.Decompress(null, 256 * 1024 * 1024));
        }
    }
}
