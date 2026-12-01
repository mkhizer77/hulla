using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Domain;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Hulla.Infrastructure.Nakama
{
    /// <summary>The photo RPCs: avatar_photo_set, avatar_photo_clear and avatar_photo_get (OQ-074).</summary>
    public sealed class NakamaAvatarPhotos : IAvatarPhotos
    {
        private readonly NakamaConnection _connection;

        public NakamaAvatarPhotos(NakamaConnection connection)
        {
            _connection = connection;
        }

        public async Awaitable<Result<string>> SetAsync(byte[] jpeg, PhotoSource source, CancellationToken cancellation)
        {
            var input = new JObject
            {
                ["jpeg"] = Convert.ToBase64String(jpeg),
                ["source"] = source switch
                {
                    PhotoSource.Facebook => "facebook",
                    PhotoSource.Google => "google",
                    _ => "upload",
                },
            };
            var body = await RpcAsync("avatar_photo_set", input, cancellation);
            var version = body.IsOk ? (string?)body.Value["photo"] : null;
            return version != null ? Result<string>.Ok(version) : Result<string>.Fail(body.IsOk ? "profile.photo_invalid" : body.Error.Code);
        }

        public async Awaitable<Result<bool>> ClearAsync(CancellationToken cancellation)
        {
            var body = await RpcAsync("avatar_photo_clear", new JObject(), cancellation);
            return body.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(body.Error);
        }

        public async Awaitable<Result<IReadOnlyList<AvatarPhoto>>> GetAsync(IReadOnlyList<string> userIds, CancellationToken cancellation)
        {
            var body = await RpcAsync("avatar_photo_get", new JObject { ["userIds"] = new JArray(userIds) }, cancellation);
            if (!body.IsOk)
            {
                return Result<IReadOnlyList<AvatarPhoto>>.Fail(body.Error);
            }

            return Result<IReadOnlyList<AvatarPhoto>>.Ok(PhotosFrom(body.Value));
        }

        /// <summary>The photos in an avatar_photo_get answer, as text; a malformed answer has none.</summary>
        public static IReadOnlyList<AvatarPhoto> PhotosFromJson(string json)
        {
            try
            {
                return PhotosFrom(JObject.Parse(json));
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return new List<AvatarPhoto>();
            }
        }

        /// <summary>The photos in an avatar_photo_get answer; a malformed entry is left out.</summary>
        private static IReadOnlyList<AvatarPhoto> PhotosFrom(JObject body)
        {
            var photos = new List<AvatarPhoto>();
            if (body["photos"] is not JArray list)
            {
                return photos;
            }

            foreach (var item in list)
            {
                var userId = (string?)item["userId"];
                var version = (string?)item["version"];
                var jpeg = (string?)item["jpeg"];
                if (userId == null || version == null || jpeg == null)
                {
                    continue;
                }

                try
                {
                    photos.Add(new AvatarPhoto(userId, version, Convert.FromBase64String(jpeg)));
                }
                catch (FormatException)
                {
                    // A broken image is treated as none: the preset face shows.
                }
            }

            return photos;
        }

        private async Awaitable<Result<JObject>> RpcAsync(string id, JObject input, CancellationToken cancellation)
        {
            var session = _connection.Session;
            if (session == null)
            {
                return Result<JObject>.Fail("session.not_signed_in");
            }

            try
            {
                var response = await _connection.Client.RpcAsync(session, id, input.ToString(Newtonsoft.Json.Formatting.None), null, cancellation);
                var body = JObject.Parse(response.Payload);
                return (bool?)body["ok"] == true
                    ? Result<JObject>.Ok(body)
                    : Result<JObject>.Fail((string?)body["error"]?["code"] ?? "social.unavailable");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"{id}: {error.Message}");
                return Result<JObject>.Fail("social.unavailable", error.GetType().Name);
            }
        }
    }
}
