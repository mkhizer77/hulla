using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Application.ViewModels;
using Hulla.Domain;
using Hulla.Infrastructure.Nakama;
using Hulla.Infrastructure.Social;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEngine;

namespace Hulla.Application.Tests
{
    /// <summary>Photo avatars on the phone (OQ-074): the crop, the cache with its fallback, and the profile's save.</summary>
    public sealed class AvatarPhotoTests
    {
        private static Awaitable<T> Done<T>(T value)
        {
            var source = new AwaitableCompletionSource<T>();
            source.SetResult(value);
            return source.Awaitable;
        }

        /// <summary>A small real JPEG of one colour, as the server would hand one back.</summary>
        private static byte[] Jpeg(Color colour, int size = 64)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGB24, false);
            var pixels = new Color[size * size];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = colour;
            }

            texture.SetPixels(pixels);
            texture.Apply();
            var bytes = texture.EncodeToJPG(90);
            UnityEngine.Object.DestroyImmediate(texture);
            return bytes;
        }

        internal sealed class FakePhotos : IAvatarPhotos
        {
            public readonly Dictionary<string, AvatarPhoto> Stored = new Dictionary<string, AvatarPhoto>();
            public readonly List<IReadOnlyList<string>> Gets = new List<IReadOnlyList<string>>();
            public readonly List<(byte[] Jpeg, PhotoSource Source)> Sets = new List<(byte[] Jpeg, PhotoSource Source)>();
            public int Clears;
            public string? Refuse;

            public Awaitable<Result<string>> SetAsync(byte[] jpeg, PhotoSource source, CancellationToken cancellation)
            {
                Sets.Add((jpeg, source));
                return Done(Refuse != null ? Result<string>.Fail(Refuse) : Result<string>.Ok("abcdef012345"));
            }

            public Awaitable<Result<bool>> ClearAsync(CancellationToken cancellation)
            {
                Clears++;
                return Done(Result<bool>.Ok(true));
            }

            public Awaitable<Result<IReadOnlyList<AvatarPhoto>>> GetAsync(IReadOnlyList<string> userIds, CancellationToken cancellation)
            {
                Gets.Add(new List<string>(userIds));
                var found = new List<AvatarPhoto>();
                foreach (var id in userIds)
                {
                    if (Stored.TryGetValue(id, out var photo))
                    {
                        found.Add(photo);
                    }
                }

                return Done(Result<IReadOnlyList<AvatarPhoto>>.Ok(found));
            }
        }

        [Test]
        public void TheCropKeepsTheCentreSquareOfAWidePicture()
        {
            // Red, green and blue bands left to right: the centre square is all green.
            var wide = new Texture2D(300, 100, TextureFormat.RGBA32, false);
            var pixels = new Color32[300 * 100];
            for (var y = 0; y < 100; y++)
            {
                for (var x = 0; x < 300; x++)
                {
                    pixels[y * 300 + x] = x < 100 ? new Color32(255, 0, 0, 255) : x < 200 ? new Color32(0, 255, 0, 255) : new Color32(0, 0, 255, 255);
                }
            }

            wide.SetPixels32(pixels);
            wide.Apply();
            Assert.AreEqual(new RectInt(100, 0, 100, 100), PhotoCrop.CentreSquare(300, 100));
            var square = PhotoCrop.Square(wide, 64);
            Assert.AreEqual(64, square.width);
            Assert.AreEqual(64, square.height);
            foreach (var corner in new[] { square.GetPixel(0, 0), square.GetPixel(63, 63), square.GetPixel(32, 32) })
            {
                Assert.Greater(corner.g, 0.9f);
                Assert.Less(corner.r, 0.1f);
                Assert.Less(corner.b, 0.1f);
            }

            UnityEngine.Object.DestroyImmediate(wide);
            UnityEngine.Object.DestroyImmediate(square);
        }

        [Test]
        public void ABigPhotoBecomesA256PixelJpegUnderTheServersCap()
        {
            var big = new Texture2D(1200, 900, TextureFormat.RGBA32, false);
            var pixels = new Color32[1200 * 900];
            var random = new System.Random(7);
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255);
            }

            big.SetPixels32(pixels);
            big.Apply();
            var jpeg = PhotoCrop.Jpeg(big);
            Assert.AreEqual(0xFF, jpeg[0]);
            Assert.AreEqual(0xD8, jpeg[1]);
            Assert.LessOrEqual(jpeg.Length, PhotoCrop.MaxBytes);
            var back = new Texture2D(2, 2);
            Assert.IsTrue(back.LoadImage(jpeg));
            Assert.AreEqual(PhotoCrop.Size, back.width);
            Assert.AreEqual(PhotoCrop.Size, back.height);
            UnityEngine.Object.DestroyImmediate(big);
            UnityEngine.Object.DestroyImmediate(back);
        }

        [Test]
        public void TheCacheFetchesInBatchesAndAnswersAgainWithoutAsking()
        {
            var photos = new FakePhotos();
            photos.Stored["a"] = new AvatarPhoto("a", "aaaaaaaaaaaa", Jpeg(Color.red));
            var cache = new AvatarPhotoCache(photos, () => 0);
            Texture2D? got = null;
            var answered = false;
            cache.Request(new PhotoRef("a", "aaaaaaaaaaaa"), t =>
            {
                got = t;
                answered = true;
            });
            Assert.IsFalse(answered, "nothing until the batch runs");
            _ = cache.FlushAsync(default);
            Assert.IsTrue(answered);
            Assert.IsNotNull(got);
            Assert.AreEqual(1, photos.Gets.Count);

            Assert.IsNotNull(cache.Cached(new PhotoRef("a", "aaaaaaaaaaaa")));
            cache.Request(new PhotoRef("a", "aaaaaaaaaaaa"), t => got = t);
            Assert.AreEqual(1, photos.Gets.Count, "the same version is not fetched again");

            Assert.IsNull(cache.Cached(new PhotoRef("a", "bbbbbbbbbbbb")), "a new version is a new photo");
            cache.Clear();
        }

        [Test]
        public void APlayerWithNoVisiblePhotoKeepsThePresetAndIsNotAskedAgainSoon()
        {
            var photos = new FakePhotos();
            var now = 0.0;
            var cache = new AvatarPhotoCache(photos, () => now);
            Texture2D? got = Texture2D.whiteTexture;
            cache.Request(new PhotoRef("stranger", null), t => got = t);
            _ = cache.FlushAsync(default);
            Assert.IsNull(got, "no photo: the caller keeps the preset");
            cache.Request(new PhotoRef("stranger", null), t => got = t);
            _ = cache.FlushAsync(default);
            Assert.AreEqual(1, photos.Gets.Count);
            now = AvatarPhotoCache.FreshSeconds + 1;
            cache.Request(new PhotoRef("stranger", null), t => got = t);
            _ = cache.FlushAsync(default);
            Assert.AreEqual(2, photos.Gets.Count, "asked again once the answer is old");
        }

        [Test]
        public void ManyPlayersAreAskedForTwelveAtATime()
        {
            var photos = new FakePhotos();
            var cache = new AvatarPhotoCache(photos, () => 0);
            for (var i = 0; i < 20; i++)
            {
                cache.Request(new PhotoRef("u" + i, null), _ => { });
            }

            _ = cache.FlushAsync(default);
            Assert.AreEqual(2, photos.Gets.Count);
            Assert.AreEqual(12, photos.Gets[0].Count);
            Assert.AreEqual(8, photos.Gets[1].Count);
        }

        private sealed class OneProfile : ISocialService
        {
            public Profile Profile = new Profile { UserId = "me", DisplayName = "Khizer", Handle = "khizer_k", Avatar = "a01", Bio = "", FriendCode = "K7Q2MXRP" };
            public readonly List<ProfileUpdate> Updates = new List<ProfileUpdate>();

            public Awaitable<Result<Profile>> MyProfileAsync(CancellationToken cancellation) => Done(Result<Profile>.Ok(Profile));

            public Awaitable<Result<Profile>> UpdateProfileAsync(ProfileUpdate update, CancellationToken cancellation)
            {
                Updates.Add(update);
                Profile.Avatar = update.Avatar ?? Profile.Avatar;
                return Done(Result<Profile>.Ok(Profile));
            }

            public Awaitable<Result<Profile>> ProfileAsync(string userId, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<IReadOnlyList<FriendEntry>>> FriendsAsync(CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<IReadOnlyList<FriendEntry>>> RecentAsync(CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> AddByCodeAsync(string friendCode, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> AddAsync(string userId, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> RemoveAsync(string userId, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> BlockAsync(string userId, CancellationToken cancellation, bool blocked = true) => throw new NotSupportedException();

            public Awaitable<Result<bool>> ReportAsync(string userId, string reason, string? tableId, string? roundId, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> SetFavouriteAsync(string userId, bool pinned, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<IReadOnlyList<FriendPresence>>> PresenceAsync(CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<bool>> SetAwayAsync(bool away, CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<IReadOnlyList<string>>> MutesAsync(CancellationToken cancellation) => throw new NotSupportedException();

            public Awaitable<Result<IReadOnlyList<string>>> SetMuteAsync(string userId, bool muted, CancellationToken cancellation) => throw new NotSupportedException();
        }

        [Test]
        public void APickedPictureIsCroppedSavedAndShownAtOnce()
        {
            var photos = new FakePhotos();
            var cache = new AvatarPhotoCache(photos, () => 0);
            var model = new ProfileViewModel(new OneProfile(), photos, cache);
            _ = model.RefreshAsync(default);
            var picked = new Texture2D(640, 480, TextureFormat.RGBA32, false);
            _ = model.SavePhotoAsync(picked, PhotoSource.Upload, default);

            Assert.AreEqual(1, photos.Sets.Count);
            Assert.AreEqual(PhotoSource.Upload, photos.Sets[0].Source);
            var sent = new Texture2D(2, 2);
            Assert.IsTrue(sent.LoadImage(photos.Sets[0].Jpeg));
            Assert.AreEqual(PhotoCrop.Size, sent.width, "the server gets the 256 px square");
            Assert.IsTrue(model.Saved);
            Assert.AreEqual("abcdef012345", model.Photo?.Version);
            Assert.IsNotNull(cache.Cached(model.Photo!.Value), "the new photo shows without a round trip");
            UnityEngine.Object.DestroyImmediate(picked);
            UnityEngine.Object.DestroyImmediate(sent);
            cache.Clear();
        }

        [Test]
        public void ARefusedPictureSaysWhyAndKeepsThePreset()
        {
            var photos = new FakePhotos { Refuse = "profile.photo_locked" };
            var model = new ProfileViewModel(new OneProfile(), photos);
            _ = model.RefreshAsync(default);
            var picked = new Texture2D(300, 300, TextureFormat.RGBA32, false);
            _ = model.SavePhotoAsync(picked, PhotoSource.Facebook, default);
            Assert.AreEqual("profile.photo_locked", model.ErrorCode);
            Assert.IsNull(model.Photo);
            UnityEngine.Object.DestroyImmediate(picked);
        }

        [Test]
        public void PickingAFaceRemovesThePhoto()
        {
            var photos = new FakePhotos();
            var social = new OneProfile();
            social.Profile.Photo = "abcdef012345";
            var model = new ProfileViewModel(social, photos);
            _ = model.RefreshAsync(default);
            Assert.IsNotNull(model.Photo);
            _ = model.SaveAvatarAsync("a01", default);
            Assert.AreEqual(1, photos.Clears, "the face the player picked is what shows");
            Assert.IsNull(model.Photo);
            Assert.AreEqual(0, social.Updates.Count, "the same face needs no update");
            _ = model.SaveAvatarAsync("a04", default);
            Assert.AreEqual("a04", social.Profile.Avatar);
        }

        [Test]
        public void TheOwnerIsToldWhenAReportHidTheirPhoto()
        {
            var social = new OneProfile();
            social.Profile.Photo = "abcdef012345";
            social.Profile.PhotoHidden = true;
            var model = new ProfileViewModel(social, new FakePhotos());
            _ = model.RefreshAsync(default);
            Assert.IsTrue(model.PhotoHidden);
        }

        [Test]
        public void ThePhotoRpcAnswerIsReadAndABrokenEntryLeftOut()
        {
            var body = ("{\"ok\":true,\"photos\":[{\"userId\":\"a\",\"version\":\"aaaaaaaaaaaa\",\"jpeg\":\"/9j/4AAQ\"},{\"userId\":\"b\",\"version\":\"bbbbbbbbbbbb\",\"jpeg\":\"%%%\"},{\"userId\":\"c\"}]}");
            var photos = NakamaAvatarPhotos.PhotosFromJson(body);
            Assert.AreEqual(1, photos.Count);
            Assert.AreEqual("a", photos[0].UserId);
            Assert.AreEqual(0xFF, photos[0].Jpeg[0]);
        }

        [Test]
        public void GooglesPictureComesFromTheIdTokenAtASharperSize()
        {
            static string B64(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var token = "h." + B64("{\"sub\":\"1\",\"picture\":\"https://lh3.googleusercontent.com/a/xyz=s96-c\"}") + ".s";
            Assert.AreEqual("https://lh3.googleusercontent.com/a/xyz=s512-c", NativeSocialSignIn.GooglePictureUrl(token));
            Assert.IsNull(NativeSocialSignIn.GooglePictureUrl("h." + B64("{\"sub\":\"1\"}") + ".s"));
            Assert.IsNull(NativeSocialSignIn.GooglePictureUrl("h." + B64("{\"picture\":\"http://plain\"}") + ".s"));
            Assert.IsNull(NativeSocialSignIn.GooglePictureUrl("not a token"));
        }

        [Test]
        public void FacebooksGreySilhouetteIsNotAPhoto()
        {
            Assert.AreEqual("https://cdn.example/p.jpg", NativeSocialSignIn.FacebookPictureUrl("{\"data\":{\"url\":\"https://cdn.example/p.jpg\",\"is_silhouette\":false}}"));
            Assert.IsNull(NativeSocialSignIn.FacebookPictureUrl("{\"data\":{\"url\":\"https://cdn.example/p.jpg\",\"is_silhouette\":true}}"));
            Assert.IsNull(NativeSocialSignIn.FacebookPictureUrl("nonsense"));
        }
    }
}
