#if UNITY_EDITOR
using System.Threading;
using Hulla.Application.Services;
using UnityEditor;
using UnityEngine;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// Shared settings for the render tests: the canvas height from HULLA_SNAPSHOT_HEIGHT, so a review can
    /// draw the same screens at 1920 and 2400, and the avatar faces read straight from the project.
    /// </summary>
    internal static class SnapSize
    {
        public static int Height(int fallback)
        {
            var value = System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_HEIGHT");
            return int.TryParse(value, out var height) && height > 0 ? height : fallback;
        }

        /// <summary>Seats with an avatar id show the face, as in the app, instead of the initial.</summary>
        public static void UseFaces() => Presentation.TableKit.AvatarArt.Packs ??= new ProjectPacks();

        private sealed class ProjectPacks : IAssetPacks
        {
            public Texture2D? LoadLocal(string address) =>
                address.StartsWith("avatars-base/", System.StringComparison.Ordinal)
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Presentation/Art/Avatars/" + address.Substring("avatars-base/".Length) + ".png")
                    : null;

            public async Awaitable<Texture2D?> LoadAsync(string address, CancellationToken cancellation)
            {
                await Awaitable.NextFrameAsync(cancellation);
                return LoadLocal(address);
            }

            public async Awaitable<long> DownloadSizeAsync(string key, CancellationToken cancellation)
            {
                await Awaitable.NextFrameAsync(cancellation);
                return 0;
            }

            public void UseRemoteRoot(string root)
            {
            }
        }
    }
}
#endif
