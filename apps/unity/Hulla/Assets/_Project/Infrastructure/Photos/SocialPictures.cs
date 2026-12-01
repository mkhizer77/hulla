using System.Threading;
using Hulla.Application.Services;
using Hulla.Domain;
using Hulla.Infrastructure.Social;
using UnityEngine;
using UnityEngine.Networking;

namespace Hulla.Infrastructure.Photos
{
    /// <summary>
    /// The player's Facebook or Google picture (OQ-074): the address through the sign-in the app already uses
    /// (Meta's SDK, Google's sign-in), then the image itself, which the crop turns into a photo like any upload.
    /// </summary>
    public sealed class SocialPictures : ISocialPicture
    {
        private readonly NativeSocialSignIn _signIn;

        public SocialPictures(NativeSocialSignIn signIn)
        {
            _signIn = signIn;
        }

        public bool Supports(SocialProvider provider) => provider != SocialProvider.Apple && _signIn.Supports(provider);

        public async Awaitable<Result<Texture2D>> PictureAsync(SocialProvider provider, CancellationToken cancellation)
        {
            var url = await _signIn.PictureUrlAsync(provider, cancellation);
            if (!url.IsOk)
            {
                return Result<Texture2D>.Fail(url.Error);
            }

            using var request = UnityWebRequestTexture.GetTexture(url.Value, false);
            await request.SendWebRequest();
            cancellation.ThrowIfCancellationRequested();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"social picture: {request.error}");
                return Result<Texture2D>.Fail("photo.download_failed");
            }

            var texture = DownloadHandlerTexture.GetContent(request);
            return texture == null ? Result<Texture2D>.Fail("profile.photo_invalid") : Result<Texture2D>.Ok(texture);
        }
    }
}
