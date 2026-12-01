using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Domain;
using Hulla.Infrastructure.Content;
using Hulla.Presentation.TableKit;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Tests
{
    /// <summary>
    /// A seat shows the player's photo only where the server sent one (a private room, a friend), and the
    /// preset face in every other case: no photo, a public table, a photo the server would not give (OQ-074).
    /// </summary>
    public sealed class AvatarPhotoFallbackTests
    {
        private sealed class Photos : IAvatarPhotos
        {
            public readonly Dictionary<string, AvatarPhoto> Stored = new Dictionary<string, AvatarPhoto>();

            public int Gets;

            private static Awaitable<T> Done<T>(T value)
            {
                var source = new AwaitableCompletionSource<T>();
                source.SetResult(value);
                return source.Awaitable;
            }

            public Awaitable<Result<string>> SetAsync(byte[] jpeg, PhotoSource source, CancellationToken cancellation) => Done(Result<string>.Ok("x"));

            public Awaitable<Result<bool>> ClearAsync(CancellationToken cancellation) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<IReadOnlyList<AvatarPhoto>>> GetAsync(IReadOnlyList<string> userIds, CancellationToken cancellation)
            {
                Gets++;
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

        private Photos _photos = null!;
        private AvatarPhotoCache _cache = null!;

        [OneTimeSetUp]
        public void LoadThePacks() => AvatarArt.Packs ??= new AddressablePacks();

        [SetUp]
        public void UseAFakeServer()
        {
            _photos = new Photos();
            var texture = new Texture2D(8, 8, TextureFormat.RGB24, false);
            _photos.Stored["sara"] = new AvatarPhoto("sara", "aaaaaaaaaaaa", texture.EncodeToJPG());
            Object.DestroyImmediate(texture);
            _cache = new AvatarPhotoCache(_photos, () => 0);
            AvatarArt.Photos = _cache;
        }

        [TearDown]
        public void Forget()
        {
            _cache.Clear();
            AvatarArt.Photos = null;
        }

        private static (VisualElement Avatar, Label Initial) Circle()
        {
            var avatar = new VisualElement();
            avatar.AddToClassList("seat__avatar");
            var initial = new Label();
            avatar.Add(initial);
            return (avatar, initial);
        }

        [Test]
        public void ASeatWithoutAPhotoShowsThePresetAndAsksNothing()
        {
            var badge = new SeatBadge();
            badge.Show("Sara", 13, false, "", avatar: "a02");
            Assert.IsTrue(badge.HasImage);
            Assert.IsFalse(AvatarArt.ShowsPhoto(badge.Q<VisualElement>(className: "seat__avatar")));
            _ = _cache.FlushAsync(default);
            Assert.AreEqual(0, _photos.Gets, "a public table sends no photo, so nothing is fetched");
        }

        [Test]
        public void APrivateRoomSeatShowsThePresetUntilThePhotoArrivesThenThePhoto()
        {
            var badge = new SeatBadge();
            badge.Show("Sara", 13, false, "", avatar: "a02", photo: new PhotoRef("sara", "aaaaaaaaaaaa"));
            var avatar = badge.Q<VisualElement>(className: "seat__avatar");
            Assert.IsTrue(badge.HasImage, "the preset face while the photo is on its way");
            Assert.IsFalse(AvatarArt.ShowsPhoto(avatar));
            _ = _cache.FlushAsync(default);
            Assert.IsTrue(AvatarArt.ShowsPhoto(avatar));
            Assert.AreEqual(DisplayStyle.None, badge.Q<Label>(className: "seat__initial").style.display.value);
        }

        [Test]
        public void APhotoTheServerWillNotGiveLeavesThePreset()
        {
            var (avatar, initial) = Circle();
            AvatarArt.Apply(avatar, initial, "a03", "Ali", new PhotoRef("ali", null));
            _ = _cache.FlushAsync(default);
            Assert.IsFalse(AvatarArt.ShowsPhoto(avatar));
            Assert.IsTrue(avatar.ClassListContains(AvatarArt.ImageClass), "the preset face stays");
        }

        [Test]
        public void ALatePhotoDoesNotLandOnACircleRedrawnForSomeoneElse()
        {
            var (avatar, initial) = Circle();
            AvatarArt.Apply(avatar, initial, "a02", "Sara", new PhotoRef("sara", "aaaaaaaaaaaa"));
            AvatarArt.Apply(avatar, initial, "a05", "Bilal");
            _ = _cache.FlushAsync(default);
            Assert.IsFalse(AvatarArt.ShowsPhoto(avatar), "the seat now belongs to Bilal, who has no photo here");
        }

        [Test]
        public void ACachedPhotoShowsAtOnceAndLeavesWhenTheSeatHasNone()
        {
            var badge = new SeatBadge();
            badge.Show("Sara", 13, false, "", avatar: "a02", photo: new PhotoRef("sara", "aaaaaaaaaaaa"));
            _ = _cache.FlushAsync(default);
            var again = new SeatBadge();
            again.Show("Sara", 13, false, "", avatar: "a02", photo: new PhotoRef("sara", "aaaaaaaaaaaa"));
            Assert.IsTrue(AvatarArt.ShowsPhoto(again.Q<VisualElement>(className: "seat__avatar")), "no wait the second time");
            again.Show("Sara", 13, false, "", avatar: "a02");
            Assert.IsFalse(AvatarArt.ShowsPhoto(again.Q<VisualElement>(className: "seat__avatar")), "a public table shows the face");
        }

        [Test]
        public void TheLobbySeatShowsThePhotoToo()
        {
            var seat = new Hulla.Presentation.Screens.Lobby.LobbySeat();
            seat.Show("Sara", false, true, "a02", false, false, false, new PhotoRef("sara", "aaaaaaaaaaaa"));
            _ = _cache.FlushAsync(default);
            Assert.IsTrue(AvatarArt.ShowsPhoto(seat.Q<VisualElement>(className: "seat__avatar")));
        }
    }
}
