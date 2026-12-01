using System.Collections.Generic;
using System.Threading;
using Hulla.Domain;
using UnityEngine;

namespace Hulla.Application.Services
{
    /// <summary>Where a photo came from; the server keeps it for support and nothing else.</summary>
    public enum PhotoSource
    {
        Upload,
        Facebook,
        Google,
    }

    /// <summary>One player's photo as the server handed it out: its version and the JPEG.</summary>
    public sealed class AvatarPhoto
    {
        public AvatarPhoto(string userId, string version, byte[] jpeg)
        {
            UserId = userId;
            Version = version;
            Jpeg = jpeg;
        }

        public string UserId { get; }

        public string Version { get; }

        public byte[] Jpeg { get; }
    }

    /// <summary>
    /// Photo avatars on the server (OQ-074): set, clear, and fetch the ones the player may see. The server
    /// answers only for the owner, their friends and the people in the same private room.
    /// </summary>
    public interface IAvatarPhotos
    {
        /// <summary>Stores the player's photo, a square JPEG; answers its version.</summary>
        Awaitable<Result<string>> SetAsync(byte[] jpeg, PhotoSource source, CancellationToken cancellation);

        /// <summary>Back to the preset face.</summary>
        Awaitable<Result<bool>> ClearAsync(CancellationToken cancellation);

        /// <summary>The photos among these players the server lets this player see; at most twelve ids a call.</summary>
        Awaitable<Result<IReadOnlyList<AvatarPhoto>>> GetAsync(IReadOnlyList<string> userIds, CancellationToken cancellation);
    }

    /// <summary>The phone's photo picker. The texture it hands back is readable, for cropping.</summary>
    public interface IPhotoPicker
    {
        /// <summary>Whether this build can open the gallery here.</summary>
        bool Available { get; }

        /// <summary>A picture from the gallery; fails <c>photo.cancelled</c> when the player backs out.</summary>
        Awaitable<Result<Texture2D>> PickAsync(CancellationToken cancellation);
    }

    /// <summary>The player's picture from a linked Facebook or Google account, through the sign-in the app already uses.</summary>
    public interface ISocialPicture
    {
        bool Supports(SocialProvider provider);

        /// <summary>The picture, readable; fails when the provider has none or the player backs out.</summary>
        Awaitable<Result<Texture2D>> PictureAsync(SocialProvider provider, CancellationToken cancellation);
    }
}
