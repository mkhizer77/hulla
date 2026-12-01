using System.Threading;
using Hulla.Application.Services;
using Hulla.Domain;
using UnityEngine;

namespace Hulla.Infrastructure.Photos
{
    /// <summary>
    /// The phone's gallery through yasirkula's Native Gallery (MIT): Android's photo picker and iOS's PHPicker,
    /// neither of which asks for the whole library; a file dialog in the editor. Desktop builds offer none.
    /// </summary>
    public sealed class GalleryPhotoPicker : IPhotoPicker
    {
        /// <summary>Big enough to crop a sharp 256 px square from, small enough to load quickly.</summary>
        private const int LoadSize = 1024;

        public bool Available =>
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            true;
#else
            false;
#endif

        public async Awaitable<Result<Texture2D>> PickAsync(CancellationToken cancellation)
        {
            if (!Available || NativeGallery.IsMediaPickerBusy())
            {
                return Result<Texture2D>.Fail("photo.unavailable");
            }

            var picked = new AwaitableCompletionSource<string?>();
            NativeGallery.GetImageFromGallery(path => picked.TrySetResult(path));
            var path = await picked.Awaitable;
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(path))
            {
                return Result<Texture2D>.Fail("photo.cancelled");
            }

            // Readable, so the crop can read its pixels; the loader turns it upright from the EXIF orientation.
            var texture = NativeGallery.LoadImageAtPath(path, LoadSize, false, false);
            return texture == null ? Result<Texture2D>.Fail("profile.photo_invalid") : Result<Texture2D>.Ok(texture);
        }
    }
}
