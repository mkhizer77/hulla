using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using UnityEngine;

namespace Hulla.Application.Social
{
    /// <summary>
    /// A player's photo where the server allows it (OQ-074). <see cref="Version"/> comes from the seat,
    /// the friends list or the profile; null means the screen does not know it and the server decides.
    /// </summary>
    public readonly struct PhotoRef
    {
        public PhotoRef(string userId, string? version)
        {
            UserId = userId;
            Version = version;
        }

        public string UserId { get; }

        public string? Version { get; }

        /// <summary>A seat or row that knows the player but has no photo for them: the preset shows.</summary>
        public static PhotoRef? From(string? userId, string? version) =>
            string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(version) ? (PhotoRef?)null : new PhotoRef(userId!, version);

        /// <summary>A friend row without a version: the server says whether there is a photo.</summary>
        public static PhotoRef? Ask(string? userId) => string.IsNullOrEmpty(userId) ? (PhotoRef?)null : new PhotoRef(userId!, null);
    }

    /// <summary>
    /// Photo textures by player, fetched in batches and kept for the session (OQ-074). A request with a
    /// version reuses the texture only when the version matches; one without a version reuses whatever was
    /// fetched in the last <see cref="FreshSeconds"/>. A player with no visible photo is remembered as
    /// none, and the caller keeps the preset face.
    /// </summary>
    public sealed class AvatarPhotoCache
    {
        public const double FreshSeconds = 600;

        /// <summary>The server answers at most this many players a call.</summary>
        public const int Batch = 12;

        private sealed class Entry
        {
            public string? Version;
            public Texture2D? Texture;
            public double FetchedAt;
        }

        private readonly IAvatarPhotos _photos;
        private readonly Func<double> _now;
        private readonly Func<CancellationToken, Awaitable>? _wait;
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly Dictionary<string, List<Action<Texture2D?>>> _waiting = new Dictionary<string, List<Action<Texture2D?>>>();
        private readonly List<string> _queue = new List<string>();
        private bool _scheduled;

        /// <param name="wait">How a batch waits for more requests (a frame in the app); null flushes only on <see cref="FlushAsync"/>.</param>
        public AvatarPhotoCache(IAvatarPhotos photos, Func<double>? now = null, Func<CancellationToken, Awaitable>? wait = null)
        {
            _photos = photos;
            _now = now ?? (() => Time.realtimeSinceStartupAsDouble);
            _wait = wait;
        }

        /// <summary>Cancels the batches of the signed-in account; set by the composition root.</summary>
        public CancellationToken Lifetime { get; set; }

        /// <summary>The photo now, when it is cached and still good for this reference; else null.</summary>
        public Texture2D? Cached(PhotoRef photo)
        {
            if (!_entries.TryGetValue(photo.UserId, out var entry) || !Good(entry, photo.Version))
            {
                return null;
            }

            return entry.Texture;
        }

        /// <summary>
        /// Calls <paramref name="done"/> with the photo, or null when there is none to show. Answers at once
        /// from the cache; otherwise after the next batch.
        /// </summary>
        public void Request(PhotoRef photo, Action<Texture2D?> done)
        {
            if (_entries.TryGetValue(photo.UserId, out var entry) && Good(entry, photo.Version))
            {
                done(entry.Texture);
                return;
            }

            if (!_waiting.TryGetValue(photo.UserId, out var list))
            {
                list = new List<Action<Texture2D?>>();
                _waiting[photo.UserId] = list;
                _queue.Add(photo.UserId);
            }

            list.Add(done);
            if (!_scheduled && _wait != null)
            {
                _scheduled = true;
                _ = ScheduledAsync();
            }
        }

        /// <summary>The player's own new photo shows at once, with no round trip.</summary>
        public void Put(string userId, string version, byte[] jpeg)
        {
            var texture = Decode(jpeg);
            Replace(userId, new Entry { Version = version, Texture = texture, FetchedAt = _now() });
        }

        /// <summary>The player's photo is gone (cleared, or another account signed in).</summary>
        public void Forget(string userId)
        {
            if (_entries.TryGetValue(userId, out var entry) && entry.Texture != null)
            {
                Release(entry.Texture);
            }

            _entries.Remove(userId);
        }

        /// <summary>Another account signed in: nothing of the last one stays.</summary>
        public void Clear()
        {
            foreach (var entry in _entries.Values)
            {
                if (entry.Texture != null)
                {
                    Release(entry.Texture);
                }
            }

            _entries.Clear();
        }

        /// <summary>Fetches every queued player, in batches of twelve, and answers everyone waiting.</summary>
        public async Awaitable FlushAsync(CancellationToken cancellation)
        {
            while (_queue.Count > 0)
            {
                var ids = _queue.GetRange(0, Math.Min(Batch, _queue.Count));
                _queue.RemoveRange(0, ids.Count);
                var result = await _photos.GetAsync(ids, cancellation);
                var found = new Dictionary<string, AvatarPhoto>();
                if (result.IsOk)
                {
                    foreach (var photo in result.Value)
                    {
                        found[photo.UserId] = photo;
                    }
                }

                foreach (var id in ids)
                {
                    Texture2D? texture = null;
                    if (found.TryGetValue(id, out var photo))
                    {
                        texture = Decode(photo.Jpeg);
                        Replace(id, new Entry { Version = photo.Version, Texture = texture, FetchedAt = _now() });
                    }
                    else if (result.IsOk)
                    {
                        // Nothing to show this player: remember that too, so lists do not ask again.
                        Replace(id, new Entry { Version = null, Texture = null, FetchedAt = _now() });
                    }

                    if (_waiting.TryGetValue(id, out var callbacks))
                    {
                        _waiting.Remove(id);
                        foreach (var callback in callbacks)
                        {
                            callback(texture);
                        }
                    }
                }
            }
        }

        private async Awaitable ScheduledAsync()
        {
            try
            {
                await _wait!(Lifetime);
                _scheduled = false;
                await FlushAsync(Lifetime);
            }
            catch (OperationCanceledException)
            {
                _scheduled = false;
                _queue.Clear();
                _waiting.Clear();
            }
        }

        private bool Good(Entry entry, string? version)
        {
            if (version != null)
            {
                return entry.Version == version && entry.Texture != null;
            }

            return _now() - entry.FetchedAt < FreshSeconds;
        }

        private void Replace(string userId, Entry entry)
        {
            if (_entries.TryGetValue(userId, out var old) && old.Texture != null && old.Texture != entry.Texture)
            {
                Release(old.Texture);
            }

            _entries[userId] = entry;
        }

        private static void Release(Texture2D texture)
        {
            if (UnityEngine.Application.isPlaying)
            {
                UnityEngine.Object.Destroy(texture);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static Texture2D? Decode(byte[] jpeg)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "avatar-photo" };
            if (texture.LoadImage(jpeg, true))
            {
                return texture;
            }

            Release(texture);
            return null;
        }
    }
}
