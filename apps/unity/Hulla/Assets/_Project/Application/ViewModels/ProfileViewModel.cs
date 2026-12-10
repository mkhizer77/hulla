using System;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Protocol;
using UnityEngine;

namespace Hulla.Application.ViewModels
{
    /// <summary>The player's own profile (GDD 10.1): the card others see, the friend code to share, and edits.</summary>
    public sealed class ProfileViewModel
    {
        private readonly ISocialService _social;
        private readonly IAvatarPhotos? _photos;
        private readonly AvatarPhotoCache? _cache;

        /// <param name="photos">Photo avatars (OQ-074); null leaves only the preset faces.</param>
        /// <param name="cache">Where the player's own new photo goes, so it shows at once.</param>
        public ProfileViewModel(ISocialService social, IAvatarPhotos? photos = null, AvatarPhotoCache? cache = null)
        {
            _social = social;
            _photos = photos;
            _cache = cache;
        }

        public event Action? Changed;

        public Profile? Profile { get; private set; }

        /// <summary>What the profile screen shows; null until the first load.</summary>
        public ProfileCard? Card => Profile == null
            ? null
            : new ProfileCard(
                Profile.DisplayName,
                Profile.Handle,
                Profile.Bio ?? "",
                Profile.FriendCode ?? "",
                Profile.Stats?.Rounds ?? 0,
                Profile.Stats?.Escapes ?? 0,
                Profile.Stats?.Bhabhis ?? 0,
                Profile.Stats?.ThullasGiven ?? 0,
                Profile.Avatar,
                Profile.Title,
                Profile.Level) { Rung = RungOf(Profile.Stats?.Rung) };

        /// <summary>The Rung side of a profile's stats; null until the first deal.</summary>
        public static RungCard? RungOf(RungStats? rung) => rung == null
            ? null
            : new RungCard(rung.Deals, rung.DealsWon, rung.Bazis, rung.BazisWon, rung.Courts, rung.CallerDeals, rung.CallerWins, rung.DefenderDeals, rung.DefenderWins,
                RungCard.Favourite(rung.Trumps?.S ?? 0, rung.Trumps?.H ?? 0, rung.Trumps?.C ?? 0, rung.Trumps?.D ?? 0));

        public string? ErrorCode { get; private set; }

        public bool Saved { get; private set; }

        /// <summary>Another account signed in: nothing of the last one stays.</summary>
        public void Reset()
        {
            Profile = null;
            ErrorCode = null;
            Saved = false;
            Changed?.Invoke();
        }

        public async Awaitable RefreshAsync(CancellationToken cancellation)
        {
            var profile = await _social.MyProfileAsync(cancellation);
            Profile = profile.IsOk ? profile.Value : Profile;
            ErrorCode = profile.IsOk ? null : profile.Error.Code;
            Changed?.Invoke();
        }

        /// <summary>The player's chosen face, or null before the profile loads.</summary>
        public string? Avatar => Profile?.Avatar;

        /// <summary>Whether this build can take photos at all.</summary>
        public bool PhotosOn => _photos != null;

        /// <summary>The player's photo, which shows instead of the face where the server allows it (OQ-074); null for none.</summary>
        public PhotoRef? Photo => PhotoRef.From(Profile?.UserId, Profile?.Photo);

        /// <summary>A report hid the photo: others see the face until the player picks another photo.</summary>
        public bool PhotoHidden => Profile?.PhotoHidden == true && Profile.Photo != null;

        /// <summary>A photo is on its way to the server.</summary>
        public bool SavingPhoto { get; private set; }

        /// <summary>
        /// Crops the picture to the centre square, shrinks it to 256 px and stores it (OQ-074). Friends and the
        /// people in a private room see it; everyone else keeps seeing the preset face.
        /// </summary>
        public async Awaitable SavePhotoAsync(Texture2D picture, PhotoSource source, CancellationToken cancellation)
        {
            if (_photos == null || SavingPhoto)
            {
                return;
            }

            SavingPhoto = true;
            Saved = false;
            Changed?.Invoke();
            try
            {
                var jpeg = PhotoCrop.Jpeg(picture);
                var result = await _photos.SetAsync(jpeg, source, cancellation);
                Saved = result.IsOk;
                ErrorCode = result.IsOk ? null : result.Error.Code;
                if (result.IsOk && Profile != null)
                {
                    Profile.Photo = result.Value;
                    Profile.PhotoHidden = null;
                    _cache?.Put(Profile.UserId, result.Value, jpeg);
                }
            }
            finally
            {
                SavingPhoto = false;
                Changed?.Invoke();
            }
        }

        /// <summary>Back to the preset face everywhere.</summary>
        public async Awaitable ClearPhotoAsync(CancellationToken cancellation)
        {
            if (_photos == null || Profile?.Photo == null)
            {
                return;
            }

            var result = await _photos.ClearAsync(cancellation);
            Saved = result.IsOk;
            ErrorCode = result.IsOk ? null : result.Error.Code;
            if (result.IsOk && Profile != null)
            {
                Profile.Photo = null;
                Profile.PhotoHidden = null;
                _cache?.Forget(Profile.UserId);
            }

            Changed?.Invoke();
        }

        /// <summary>The player picks one of the preset faces (GDD 15.6); the seats show it from the next table state. A photo makes way for it.</summary>
        public async Awaitable SaveAvatarAsync(string avatar, CancellationToken cancellation)
        {
            if (Profile?.Photo != null)
            {
                await ClearPhotoAsync(cancellation);
            }

            if (Profile != null && Profile.Avatar == avatar)
            {
                return;
            }

            var result = await _social.UpdateProfileAsync(new ProfileUpdate { Avatar = avatar }, cancellation);
            Saved = result.IsOk;
            Profile = result.IsOk ? result.Value : Profile;
            ErrorCode = result.IsOk ? null : result.Error.Code;
            Changed?.Invoke();
        }

        /// <summary>Saves only what changed; an unchanged field is left out of the update.</summary>
        public async Awaitable SaveAsync(string displayName, string handle, string bio, CancellationToken cancellation)
        {
            var current = Profile;
            var update = new ProfileUpdate
            {
                DisplayName = current == null || displayName.Trim() != current.DisplayName ? displayName.Trim() : null,
                // An empty field keeps the handle: the page leaves a made-up handle out of the field.
                Handle = handle.Trim().Length > 0 && (current == null || handle.Trim() != current.Handle) ? handle.Trim() : null,
                Bio = current == null || bio.Trim() != current.Bio ? bio.Trim() : null,
            };
            Saved = false;
            if (update.DisplayName == null && update.Handle == null && update.Bio == null)
            {
                Saved = true;
                Changed?.Invoke();
                return;
            }

            var result = await _social.UpdateProfileAsync(update, cancellation);
            Saved = result.IsOk;
            Profile = result.IsOk ? result.Value : Profile;
            ErrorCode = result.IsOk ? null : result.Error.Code;
            Changed?.Invoke();
        }
    }
}
