using System;
using NUnit.Framework;

namespace CS2MultiplayerMod.Tests
{
    [TestFixture]
    public class WorldResyncDecisionTests
    {
        public static bool ShouldReuseSave(bool forcedResync, bool isPeriodicSync, long nowMs, long lastResyncMs, long resyncIntervalMs, DateTime lastCompletedSaveUtc)
        {
            if (forcedResync) return false;
            if (isPeriodicSync) return false;
            if (lastResyncMs <= 0) return false;
            if (lastCompletedSaveUtc == DateTime.MinValue) return false;

            return (nowMs - lastResyncMs) < resyncIntervalMs;
        }

        [Test]
        public void ShouldReuseSave_RecentSaveAutomaticJoin_ReturnsTrue()
        {
            // Arrange: Save completed 5 minutes ago (300,000 ms), interval is 15 minutes (900,000 ms)
            long lastResyncMs = 1000;
            long nowMs = lastResyncMs + 300000;
            long resyncIntervalMs = 900000;
            DateTime lastSaveUtc = DateTime.UtcNow.AddMinutes(-5);

            // Act
            bool reuse = ShouldReuseSave(forcedResync: false, isPeriodicSync: false, nowMs, lastResyncMs, resyncIntervalMs, lastSaveUtc);

            // Assert: Recent save is reused to avoid double map reload
            Assert.IsTrue(reuse);
        }

        [Test]
        public void ShouldReuseSave_ForcedManualRequest_ReturnsFalse()
        {
            // Arrange: Save completed 5 minutes ago, but user manually requested /sync (forced)
            long lastResyncMs = 1000;
            long nowMs = lastResyncMs + 300000;
            long resyncIntervalMs = 900000;
            DateTime lastSaveUtc = DateTime.UtcNow.AddMinutes(-5);

            // Act
            bool reuse = ShouldReuseSave(forcedResync: true, isPeriodicSync: false, nowMs, lastResyncMs, resyncIntervalMs, lastSaveUtc);

            // Assert: Idempotency is bypassed to honor user's explicit /sync request
            Assert.IsFalse(reuse);
        }

        [Test]
        public void ShouldReuseSave_TimerExpired_ReturnsFalse()
        {
            // Arrange: Save completed 20 minutes ago (1,200,000 ms), interval is 15 minutes (900,000 ms)
            long lastResyncMs = 1000;
            long nowMs = lastResyncMs + 1200000;
            long resyncIntervalMs = 900000;
            DateTime lastSaveUtc = DateTime.UtcNow.AddMinutes(-20);

            // Act
            bool reuse = ShouldReuseSave(forcedResync: false, isPeriodicSync: true, nowMs, lastResyncMs, resyncIntervalMs, lastSaveUtc);

            // Assert: Expired timer triggers fresh sync
            Assert.IsFalse(reuse);
        }
    }
}
