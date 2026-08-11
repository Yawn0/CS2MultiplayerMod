using System;
using System.IO;
using CS2MultiplayerMod.Core.Diagnostics;
using CS2MultiplayerMod.Core.Networking;
using CS2MultiplayerMod.Core.Protocol.Messages;
using CS2MultiplayerMod.Core.Session;

namespace CS2MultiplayerMod.Game
{
    public sealed partial class MultiplayerService
    {
        /// <summary>Stream the newest existing save - explicit fallback when a fresh save failed.</summary>
        public void StreamWorld(ConnectionId target) => StreamWorld(target, DateTime.MinValue);

        /// <summary>
        /// Host: stream a savegame to one peer (<paramref name="target"/>) or all
        /// (<see cref="ConnectionId.None"/>). When <paramref name="writtenAfterUtc"/> is given, only a
        /// save from the just-completed save task qualifies. Called by <see cref="WorldResyncSystem"/>.
        /// </summary>
        public void StreamWorld(ConnectionId target, DateTime writtenAfterUtc)
        {
            if (_session.Role != SessionRole.Host) return;

            string targetText = DescribeWorldTarget(target);
            _log.Info("[MP] World stream requested for " + targetText +
                      (writtenAfterUtc > DateTime.MinValue
                          ? " using save written after " + writtenAfterUtc.ToString("O") + "."
                          : " using newest available save."));

            string save = FindNewestSave(writtenAfterUtc);
            if (save == null)
            {
                if (writtenAfterUtc > DateTime.MinValue)
                    _log.Warn("[MP] The completed save task produced no new .cok on disk; " +
                              "not streaming stale state to " + targetText + ". (/sync will retry.)");
                else
                    _log.Warn("[MP] No savegame to stream yet for " + targetText + ".");
                return;
            }

            FileInfo info = null;
            byte[] bytes = null;
            var readSw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                info = new FileInfo(save);
                _log.Info("[MP] Preparing world stream to " + targetText +
                          ": save='" + info.Name + "'" +
                          " size=" + (info.Length / 1024) + " KB" +
                          " modifiedUtc=" + info.LastWriteTimeUtc.ToString("O") + ".");

                bytes = ReadSaveBytesWithRetry(save, _log);
                if (bytes == null) return; // already logged

                if (bytes.Length == 0 || bytes.Length > MaxSaveBlobBytes)
                {
                    _log.Warn("[MP] Save '" + Path.GetFileName(save) + "' has implausible size " +
                              bytes.Length + "; not streaming to " + targetText + ".");
                    Diagnostics.FlightRecorder.Note("save implausible size=" + bytes.Length + " for " + info.Name);
                    return;
                }

                readSw.Stop();
                if (readSw.ElapsedMilliseconds > 200)
                    _log.Info("[MP] Save read took " + readSw.ElapsedMilliseconds + "ms (" + (bytes.Length / (1024 * 1024)) + " MB).");
                Diagnostics.FlightRecorder.Note("save read done in " + readSw.ElapsedMilliseconds + "ms size=" + (bytes.Length >> 10) + "KB for " + info.Name);

                // Phase 3: compress map blob (join only) - GZip Fastest. Wire size checked by blob framing,
                // raw size already validated above. Log both sizes for telemetry.
                byte[] wireBytes = bytes;
                bool wasCompressed = false;
                if (bytes.Length >= 4 * 1024) // skip tiny saves
                {
                    var compSw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        byte[] compressed = Core.Protocol.BlobCompression.Compress(bytes);
                        compSw.Stop();
                        if (compressed != null && compressed.Length < bytes.Length)
                        {
                            int savedKb = (bytes.Length - compressed.Length) >> 10;
                            int savedPct = (int)((1.0 - (double)compressed.Length / bytes.Length) * 100);
                            _log.Info("[MP] Map blob compressed raw " + (bytes.Length >> 10) + "KB -> wire " + (compressed.Length >> 10) + "KB in " + compSw.ElapsedMilliseconds + "ms (saved " + savedKb + "KB " + savedPct + "%).");
                            Diagnostics.FlightRecorder.Note("map blob compressed raw=" + (bytes.Length >> 10) + "KB wire=" + (compressed.Length >> 10) + "KB in " + compSw.ElapsedMilliseconds + "ms");
                            wireBytes = compressed;
                            wasCompressed = true;
                        }
                        else
                        {
                            compSw.Stop();
                            _log.Info("[MP] Map blob compression skipped (raw " + (bytes.Length >> 10) + "KB, compressed " + (compressed != null ? compressed.Length >> 10 : -1) + "KB) in " + compSw.ElapsedMilliseconds + "ms.");
                            Diagnostics.FlightRecorder.Note("map blob compression skipped raw=" + (bytes.Length >> 10) + "KB in " + compSw.ElapsedMilliseconds + "ms");
                        }
                    }
                    catch (Exception ex)
                    {
                        compSw.Stop();
                        _log.Warn("[MP] Map blob compression failed after " + compSw.ElapsedMilliseconds + "ms: " + ex.Message + " - sending raw.");
                        Diagnostics.FlightRecorder.NoteException("map compress", ex);
                    }
                }

                if (target.IsNone) _session.SendBlob(MapChannel, wireBytes);
                else _session.SendBlobTo(target, MapChannel, wireBytes);
                _log.Info("[MP] Streamed world '" + Path.GetFileName(save) + "' raw " + (bytes.Length >> 10) + "KB wire " + (wireBytes.Length >> 10) + "KB" + (wasCompressed ? " (compressed)" : "") + " to " + targetText + ".");
                Diagnostics.FlightRecorder.Note("world streamed raw=" + (bytes.Length >> 10) + "KB wire=" + (wireBytes.Length >> 10) + "KB to " + targetText);
            }
            catch (Exception ex)
            {
                readSw.Stop();
                _log.Error("[MP] Failed to read/send save to " + targetText + ": " + ex.GetType().Name + ": " + ex.Message);
                Diagnostics.FlightRecorder.NoteException("world stream read/send", ex);
            }
        }

        private void LoadReceivedMap(byte[] data)
        {
            int wireKb = data != null ? data.Length >> 10 : 0;
            _log.Info("[MP] Map blob delivered to game layer (" + wireKb + " KB wire); staging and loading.");
            Diagnostics.FlightRecorder.Note("world blob received " + wireKb + " KB wire; reloading world");

            // Phase 3: decompress if host sent GZip (protocol v17). Raw .cok passes through.
            // Decompression is bounded by MaxSaveBlobBytes to avoid zip-bomb.
            if (data != null && Core.Protocol.BlobCompression.IsCompressed(data))
            {
                var decompSw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    byte[] decompressed = Core.Protocol.BlobCompression.Decompress(data, MaxSaveBlobBytes);
                    decompSw.Stop();
                    _log.Info("[MP] Map blob decompressed wire " + wireKb + "KB -> " + (decompressed.Length >> 10) + "KB in " + decompSw.ElapsedMilliseconds + "ms.");
                    Diagnostics.FlightRecorder.Note("map blob decompressed wire=" + wireKb + "KB raw=" + (decompressed.Length >> 10) + "KB in " + decompSw.ElapsedMilliseconds + "ms");
                    data = decompressed;
                }
                catch (Exception ex)
                {
                    decompSw.Stop();
                    _log.Error("[MP] Map blob decompression failed after " + decompSw.ElapsedMilliseconds + "ms: " + ex.GetType().Name + ": " + ex.Message);
                    Diagnostics.FlightRecorder.NoteException("map decompress", ex);
                    SetPhase(ClientWorldPhase.WaitingForMap);
                    _log.Warn("[MP] Could not decompress host world; still connected - use /sync to request again.");
                    return;
                }
            }
            else if (data != null)
            {
                // Validate raw size before staging - a corrupt blob could claim 0 or >256MB.
                if (data.Length == 0 || data.Length > MaxSaveBlobBytes)
                {
                    _log.Warn("[MP] Map blob has implausible raw size " + data.Length + "; not staging.");
                    Diagnostics.FlightRecorder.Note("map blob implausible raw size=" + data.Length);
                    SetPhase(ClientWorldPhase.WaitingForMap);
                    return;
                }
            }

            // Purge every sync inbox before the reload: queued commands describe the pre-reload
            // world and would apply stale edits (or reference vanished entities) on the new one.
            Sync.Infrastructure.SyncInbox.DrainAll();
            SetPhase(ClientWorldPhase.LoadingMap);
            if (!JoinMapLoader.StageAndLoad(data, _log))
            {
                // Defined, recoverable state instead of a half-connected limbo.
                SetPhase(ClientWorldPhase.WaitingForMap);
                _log.Warn("[MP] Could not auto-load the host world. Still connected - use /sync to " +
                          "request it again, or load '" + JoinMapLoader.TransientName + "' from Load Game.");
            }
        }

        // Cache last scan to avoid repeated AllDirectories walks during join bursts.
        private static string _cachedSavesDir;
        private static string _cachedNewestPath;
        private static DateTime _cachedNewestTime = DateTime.MinValue;
        private static DateTime _cachedScanUtc = DateTime.MinValue;
        private static readonly TimeSpan _cacheTtl = TimeSpan.FromSeconds(5);

        private static string FindNewestSave(DateTime writtenAfterUtc)
        {
            string dir = JoinMapLoader.SavesDirectory();
            if (string.IsNullOrEmpty(dir))
            {
                Mod.log.Warn("[MP] Saves directory unknown; cannot find save to stream.");
                Diagnostics.FlightRecorder.Note("save scan: no saves dir");
                return null;
            }

            if (!Directory.Exists(dir))
            {
                Mod.log.Warn("[MP] Saves folder not found at '" + dir + "'; cannot find save to stream.");
                Diagnostics.FlightRecorder.Note("save scan: dir missing");
                return null;
            }

            // Use cache for fallback scans (writtenAfterUtc == MinValue) when caller is polling
            // for "newest available save" repeatedly. Join scans with a specific timestamp bypass cache.
            bool isFallbackScan = writtenAfterUtc == DateTime.MinValue;
            if (isFallbackScan && _cachedSavesDir == dir && DateTime.UtcNow - _cachedScanUtc < _cacheTtl && _cachedNewestPath != null)
            {
                try
                {
                    if (File.Exists(_cachedNewestPath))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(_cachedNewestPath);
                        if (t > writtenAfterUtc && Path.GetFileNameWithoutExtension(_cachedNewestPath) != JoinMapLoader.TransientName)
                            return _cachedNewestPath;
                    }
                }
                catch { /* cache stale, fall through to scan */ }
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            string newest = null;
            DateTime newestTime = writtenAfterUtc;
            int scanned = 0;
            int skippedTransient = 0;
            try
            {
                // Saves are in Saves/<SteamID>/*.cok (e.g. Saves/76561197960271872/*.cok), not top-level.
                // TopDirectoryOnly finds 0 files and made join never stream (client stuck WaitingForMap).
                // Keep AllDirectories but with caching and bounded scan to stay fast on HDD.
                foreach (string file in Directory.EnumerateFiles(dir, "*.cok", SearchOption.AllDirectories))
                {
                    scanned++;
                    if (Path.GetFileNameWithoutExtension(file) == JoinMapLoader.TransientName)
                    {
                        skippedTransient++;
                        continue;
                    }

                    DateTime t;
                    try { t = File.GetLastWriteTimeUtc(file); }
                    catch (Exception ex)
                    {
                        Mod.log.Warn("[MP] Could not read timestamp for '" + Path.GetFileName(file) + "': " + ex.Message);
                        Diagnostics.FlightRecorder.Note("save scan: timestamp failed " + Path.GetFileName(file));
                        continue;
                    }

                    if (t <= newestTime) continue;
                    newestTime = t;
                    newest = file;
                }
            }
            catch (Exception ex)
            {
                Mod.log.Warn("[MP] Could not scan Saves folder '" + dir + "': " + ex.Message);
                Diagnostics.FlightRecorder.NoteException("save scan", ex);
                return null;
            }
            finally
            {
                sw.Stop();
                long elapsedMs = sw.ElapsedMilliseconds;
                // Log only if slow or found nothing — keeps flight log quiet on fast SSD.
                if (elapsedMs > 50 || newest == null)
                    Diagnostics.FlightRecorder.Note("save scan done in " + elapsedMs + "ms scanned=" + scanned + " skippedTransient=" + skippedTransient + " found=" + (newest != null ? Path.GetFileName(newest) : "none"));
                else
                    Mod.Verbose("[MP] Save scan done in " + elapsedMs + "ms, found " + (newest != null ? Path.GetFileName(newest) : "none") + ".");

                if (isFallbackScan && newest != null)
                {
                    _cachedSavesDir = dir;
                    _cachedNewestPath = newest;
                    _cachedNewestTime = newestTime;
                    _cachedScanUtc = DateTime.UtcNow;
                }
            }

            return newest;
        }

        // Test seam: pure logic without touching the filesystem clock. Exposed for unit tests.
        public static string FindNewestSaveForTest(string dir, DateTime writtenAfterUtc, System.Collections.Generic.IEnumerable<(string path, DateTime time)> entries)
        {
            if (string.IsNullOrEmpty(dir) || entries == null) return null;
            string newest = null;
            DateTime newestTime = writtenAfterUtc;
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.path)) continue;
                if (Path.GetFileNameWithoutExtension(e.path) == JoinMapLoader.TransientName) continue;
                if (e.time <= newestTime) continue;
                newestTime = e.time;
                newest = e.path;
            }
            return newest;
        }

        private static byte[] ReadSaveBytesWithRetry(string path, IModLogger log)
        {
            const int maxAttempts = 2;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    // Use FileStream with sequential scan hint; File.ReadAllBytes does similar but we
                    // can retry on IOException when AV or game is still flushing the file.
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, FileOptions.SequentialScan))
                    {
                        if (fs.Length == 0 || fs.Length > MaxSaveBlobBytes)
                        {
                            // Let caller validate size, but avoid allocating huge array for >MaxSaveBlobBytes
                            if (fs.Length > MaxSaveBlobBytes) return new byte[fs.Length > int.MaxValue ? 0 : (int)fs.Length]; // caller will reject
                        }

                        var bytes = new byte[fs.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = fs.Read(bytes, read, bytes.Length - read);
                            if (n == 0) break;
                            read += n;
                        }

                        if (read != bytes.Length)
                            throw new IOException("Short read: expected " + bytes.Length + " got " + read);
                        return bytes;
                    }
                }
                catch (IOException ex) when (attempt < maxAttempts)
                {
                    log.Warn("[MP] Save file busy/locked, retrying in 100ms (attempt " + attempt + "/" + maxAttempts + "): " + ex.Message);
                    Diagnostics.FlightRecorder.Note("save read retry " + attempt + " for " + Path.GetFileName(path));
                    System.Threading.Thread.Sleep(100);
                }
                catch (Exception ex)
                {
                    log.Error("[MP] Failed to read save '" + Path.GetFileName(path) + "': " + ex.GetType().Name + ": " + ex.Message);
                    Diagnostics.FlightRecorder.NoteException("save read", ex);
                    return null;
                }
            }

            return null;
        }

        private string DescribeWorldTarget(ConnectionId target)
        {
            if (target.IsNone) return "all clients";

            foreach (Peer peer in _session.Peers)
            {
                if (peer.Connection != target) continue;
                return peer.ToString();
            }

            return target.ToString();
        }

        private void RecordRemotePlayer(PlayerStateMessage state)
        {
            // Ignore our own echo; we already know where we are.
            if (state.PlayerId == _session.LocalPlayerId) return;

            var player = _remotePlayers.GetOrAdd(state.PlayerId, id => new RemotePlayer { PlayerId = id });
            player.X = state.PosX;
            player.Y = state.PosY;
            player.Z = state.PosZ;
            player.EyeX = state.EyeX;
            player.EyeY = state.EyeY;
            player.EyeZ = state.EyeZ;
            player.Yaw = state.Yaw;
            player.LastUpdateMs = _clock.ElapsedMilliseconds;
        }

    }
}
