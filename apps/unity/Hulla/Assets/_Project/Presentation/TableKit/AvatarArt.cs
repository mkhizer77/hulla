using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Social;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The avatar set (GDD 15.6): placeholder faces in the <c>avatars-base</c> Addressables group,
    /// which ships in the binary, one address per id, until the contractor art lands. A seat whose
    /// avatar is unknown keeps the tinted initial of its name.
    /// </summary>
    public static class AvatarArt
    {
        public const string ImageClass = "seat__avatar--image";

        /// <summary>Set once by the composition root; without it every seat shows its initial.</summary>
        public static IAssetPacks? Packs { get; set; }

        /// <summary>Photo avatars (OQ-074); set by the composition root. Without it every circle shows its preset.</summary>
        public static AvatarPhotoCache? Photos { get; set; }

        /// <summary>The photo a circle is waiting for, so a late answer for an earlier player is dropped.</summary>
        private sealed class PhotoTag
        {
            public PhotoTag(PhotoRef photo)
            {
                Photo = photo;
            }

            public PhotoRef Photo { get; }
        }

        /// <summary>
        /// The preset face first, then the player's photo once it is here, where the server lets this player see
        /// it. <paramref name="photo"/> null (a public table, a stranger) keeps the preset.
        /// </summary>
        public static void Apply(VisualElement avatar, Label initial, string? id, string name, PhotoRef? photo)
        {
            if (photo is not { } wanted || Photos == null)
            {
                Apply(avatar, initial, id, name);
                return;
            }

            var cached = Photos.Cached(wanted);
            if (cached != null)
            {
                avatar.userData = null;
                ShowPhoto(avatar, initial, cached);
                return;
            }

            Apply(avatar, initial, id, name);
            var tag = new PhotoTag(wanted);
            avatar.userData = tag;
            Photos.Request(wanted, texture =>
            {
                // Redrawn for someone else, or for no photo, while this one was on its way.
                if (!ReferenceEquals(avatar.userData, tag))
                {
                    return;
                }

                avatar.userData = null;
                if (texture != null)
                {
                    ShowPhoto(avatar, initial, texture);
                }
            });
        }

        /// <summary>Whether the circle shows a photo rather than a preset face or an initial.</summary>
        public static bool ShowsPhoto(VisualElement avatar) => avatar.ClassListContains(PhotoClass);

        public const string PhotoClass = "seat__avatar--photo";

        private static void ShowPhoto(VisualElement avatar, Label initial, Texture2D photo)
        {
            avatar.AddToClassList(ImageClass);
            avatar.AddToClassList(PhotoClass);
            avatar.style.backgroundImage = new StyleBackground(photo);
            initial.style.display = DisplayStyle.None;
            foreach (var cls in AvatarTint.Classes)
            {
                avatar.RemoveFromClassList(cls);
            }
        }

        private static readonly Dictionary<string, Texture2D?> Cache = new Dictionary<string, Texture2D?>();

        /// <summary>The avatar set's ids, in the order of content/avatars/v1.json.</summary>
        public static readonly string[] Ids = { "a01", "a02", "a03", "a04", "a05", "a06", "a07", "a08" };

        /// <summary>
        /// A player's starting avatar, the same pick the server makes for a new account (server
        /// content/avatars.ts avatarForAccount): the first two bytes of SHA-256 over the user id.
        /// </summary>
        public static string ForAccount(string? userId)
        {
            if (string.IsNullOrEmpty(userId))
            {
                return Ids[0];
            }

            using var sha = System.Security.Cryptography.SHA256.Create();
            var digest = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(userId));
            var n = (digest[0] << 8) | digest[1];
            return Ids[n % Ids.Length];
        }

        /// <summary>The face for an avatar id, or null when the set has no such file.</summary>
        public static Texture2D? Find(string? id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            if (Packs == null)
            {
                return null;
            }

            if (!Cache.TryGetValue(id!, out var texture))
            {
                texture = Packs.LoadLocal("avatars-base/" + id);
                Cache[id!] = texture;
            }

            return texture;
        }

        /// <summary>Puts the face on the circle, or the tinted initial of the name when there is none.</summary>
        public static void Apply(VisualElement avatar, Label initial, string? id, string name)
        {
            // A photo still on its way for this circle no longer belongs here.
            avatar.userData = null;
            var face = Find(id);
            initial.text = name.Length == 0 ? "?" : name.Substring(0, 1).ToUpperInvariant();
            if (face == null)
            {
                Clear(avatar, initial);
                AvatarTint.Apply(avatar, name);
                return;
            }

            avatar.AddToClassList(ImageClass);
            avatar.RemoveFromClassList(PhotoClass);
            avatar.style.backgroundImage = new StyleBackground(face);
            initial.style.display = DisplayStyle.None;
            foreach (var cls in AvatarTint.Classes)
            {
                avatar.RemoveFromClassList(cls);
            }
        }

        /// <summary>Back to a plain circle with the initial showing.</summary>
        public static void Clear(VisualElement avatar, Label initial)
        {
            avatar.RemoveFromClassList(ImageClass);
            avatar.RemoveFromClassList(PhotoClass);
            avatar.style.backgroundImage = new StyleBackground(StyleKeyword.Null);
            initial.style.display = DisplayStyle.Flex;
            foreach (var cls in AvatarTint.Classes)
            {
                avatar.RemoveFromClassList(cls);
            }
        }
    }
}
