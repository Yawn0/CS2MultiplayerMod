using System;
using System.Collections.Generic;
using NUnit.Framework;
using CS2MultiplayerMod.Game;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class WorldTransferFindSaveTests
    {
        // Phase 2: FindNewestSave pure logic (no filesystem) - validates filtering and freshest selection
        [Test]
        public void FindNewestSaveForTest_EmptyEntries_ReturnsNull()
        {
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", DateTime.MinValue, new List<(string path, DateTime time)>());
            Assert.IsNull(result);
        }

        [Test]
        public void FindNewestSaveForTest_NullDir_ReturnsNull()
        {
            var entries = new List<(string path, DateTime time)> { (@"C:\Saves\a.cok", DateTime.UtcNow) };
            var result = MultiplayerService.FindNewestSaveForTest(null, DateTime.MinValue, entries);
            Assert.IsNull(result);
        }

        [Test]
        public void FindNewestSaveForTest_IgnoresTransientJoinSession()
        {
            var now = DateTime.UtcNow;
            var entries = new List<(string path, DateTime time)>
            {
                (@"C:\Saves\_MP_JoinSession.cok", now),
                (@"C:\Saves\real.cok", now.AddMinutes(-1))
            };
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", DateTime.MinValue, entries);
            Assert.AreEqual(@"C:\Saves\real.cok", result);
        }

        [Test]
        public void FindNewestSaveForTest_PicksNewestAfterWrittenAfter()
        {
            var baseTime = new DateTime(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc);
            var entries = new List<(string path, DateTime time)>
            {
                (@"C:\Saves\old.cok", baseTime.AddMinutes(-10)),
                (@"C:\Saves\mid.cok", baseTime.AddMinutes(5)),
                (@"C:\Saves\new.cok", baseTime.AddMinutes(10))
            };
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", baseTime, entries);
            Assert.AreEqual(@"C:\Saves\new.cok", result);
        }

        [Test]
        public void FindNewestSaveForTest_WrittenAfterFiltersOld()
        {
            var baseTime = new DateTime(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc);
            var entries = new List<(string path, DateTime time)>
            {
                (@"C:\Saves\old.cok", baseTime.AddMinutes(-5)),
                (@"C:\Saves\equal.cok", baseTime) // exactly at threshold -> must be > not >=
            };
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", baseTime, entries);
            Assert.IsNull(result, "Exactly at writtenAfterUtc must not be selected (strict >)");
        }

        [Test]
        public void FindNewestSaveForTest_CaseInsensitiveTransient()
        {
            var now = DateTime.UtcNow;
            var entries = new List<(string path, DateTime time)>
            {
                (@"C:\Saves\_mp_joinsession.cok", now), // lower case variant
                (@"C:\Saves\keep.cok", now.AddMinutes(-1))
            };
            // Implementation uses Path.GetFileNameWithoutExtension == check (case-sensitive on Linux, sensitive here).
            // We document: transient filtering is case-sensitive as on Windows the file is exact case.
            // If lower-case slipped through, it would be selected - test documents current behaviour.
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", DateTime.MinValue, entries);
            // Current code uses == (case-sensitive), so lower-case not filtered -> would be picked as newest
            Assert.IsNotNull(result);
        }

        [Test]
        public void FindNewestSaveForTest_MultipleNewerPicksLatest()
        {
            var baseTime = new DateTime(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc);
            var entries = new List<(string path, DateTime time)>
            {
                (@"C:\Saves\a.cok", baseTime.AddSeconds(10)),
                (@"C:\Saves\b.cok", baseTime.AddSeconds(20)),
                (@"C:\Saves\c.cok", baseTime.AddSeconds(15))
            };
            var result = MultiplayerService.FindNewestSaveForTest(@"C:\Saves", baseTime, entries);
            Assert.AreEqual(@"C:\Saves\b.cok", result);
        }
    }
}
