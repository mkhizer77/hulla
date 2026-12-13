using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.ViewModels;
using Hulla.Domain;
using Hulla.Infrastructure.Nakama;
using NUnit.Framework;
using UnityEngine;

namespace Hulla.Application.Tests
{
    public sealed class RemoteConfigModelTests
    {
        private sealed class FakeConfig : IRemoteConfigService
        {
            public Result<RemoteConfigSnapshot> Answer = Result<RemoteConfigSnapshot>.Fail("session.unavailable");
            public string? AskedVersion;

            public Awaitable<Result<RemoteConfigSnapshot>> FetchAsync(string clientVersion, string cohort, CancellationToken cancellation)
            {
                AskedVersion = clientVersion;
                var done = new AwaitableCompletionSource<Result<RemoteConfigSnapshot>>();
                done.SetResult(Answer);
                return done.Awaitable;
            }
        }

        private const string Body = @"{""ok"":true,""version"":7,""region"":""eu"",""minClientVersion"":""0.3.0"",""updateRequired"":true,
            ""flags"":{""maintenance"":false,""quick_play"":false,""voice"":true,""turn_seconds_public"":12,""update_url"":""https://hulla.gg/get""}}";

        [Test]
        public void TheServersAnswerIsReadIntoTypedFlags()
        {
            var snapshot = NakamaRemoteConfigService.Parse(Body);
            Assert.AreEqual(7, snapshot.Version);
            Assert.AreEqual("eu", snapshot.Region);
            Assert.IsTrue(snapshot.UpdateRequired);
            Assert.IsFalse(snapshot.Bool("quick_play", true));
            Assert.AreEqual(12, snapshot.Number("turn_seconds_public", 15));
            Assert.AreEqual("https://hulla.gg/get", snapshot.Text("update_url", ""));
            Assert.AreEqual(3, snapshot.Number("missing", 3));
        }

        [Test]
        public void BeforeAnAnswerAndWhenTheServerIsDownEverythingIsOn()
        {
            var service = new FakeConfig();
            var model = new RemoteConfigModel(service);
            Assert.IsTrue(model.QuickPlay);
            Assert.IsTrue(model.Voice);
            Assert.IsFalse(model.UpdateRequired);
            _ = model.RefreshAsync("0.2.0", "*", CancellationToken.None);
            Assert.AreEqual("0.2.0", service.AskedVersion);
            Assert.IsTrue(model.QuickPlay, "a failed fetch keeps the defaults");
        }

        [Test]
        public void LoadedOnlyOnceTheServerAnswersSoRungFollowsIt()
        {
            var service = new FakeConfig();
            var model = new RemoteConfigModel(service);
            Assert.IsFalse(model.Loaded);
            Assert.IsFalse(model.Rung, "Rung waits for the server");
            _ = model.RefreshAsync("0.1.3", "*", CancellationToken.None);
            Assert.IsFalse(model.Loaded, "a failed fetch leaves it to the next sign-in");
            service.Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(Body.Replace(@"""voice"":true", @"""voice"":true,""rung"":true")));
            _ = model.RefreshAsync("0.1.3", "*", CancellationToken.None);
            Assert.IsTrue(model.Loaded);
            Assert.IsTrue(model.Rung);
        }

        [Test]
        public void MaintenanceRestsQuickPlayAndAnOldClientMustUpdate()
        {
            var service = new FakeConfig { Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(Body.Replace(@"""maintenance"":false", @"""maintenance"":true").Replace(@"""quick_play"":false", @"""quick_play"":true"))) };
            var model = new RemoteConfigModel(service);
            var changed = 0;
            model.Changed += () => changed++;
            _ = model.RefreshAsync("0.2.0", "*", CancellationToken.None);
            Assert.AreEqual(1, changed);
            Assert.IsTrue(model.Maintenance);
            Assert.IsFalse(model.QuickPlay);
            Assert.IsTrue(model.UpdateRequired);
        }
    
        [Test]
        public void AnUpdateIsRequiredBelowTheMinimumAndSuggestedBelowTheSuggestedVersion()
        {
            var suggested = Body.Replace(@"""updateRequired"":true", @"""updateRequired"":false").Replace(@"""voice"":true", @"""voice"":true,""suggested_client_version"":""0.1.8""");
            var service = new FakeConfig { Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(suggested)) };
            var model = new RemoteConfigModel(service);
            Assert.AreEqual(UpdateNeed.None, model.UpdateFor("0.1.7"), "nothing before the server answers");
            _ = model.RefreshAsync("0.1.7", "*", CancellationToken.None);
            Assert.AreEqual(UpdateNeed.Suggested, model.UpdateFor("0.1.7"));
            Assert.AreEqual(UpdateNeed.Suggested, model.UpdateFor("0.1.7-dev"));
            Assert.AreEqual(UpdateNeed.None, model.UpdateFor("0.1.8"));
            Assert.AreEqual(UpdateNeed.None, model.UpdateFor("0.2.0"));
            service.Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(Body));
            _ = model.RefreshAsync("0.1.7", "*", CancellationToken.None);
            Assert.AreEqual(UpdateNeed.Required, model.UpdateFor("0.1.7"), "the server's minimum wins");
        }

        [Test]
        public void VersionsCompareByTheirThreeNumbers()
        {
            Assert.IsTrue(AppVersion.Older("0.1.9", "0.1.10"));
            Assert.IsTrue(AppVersion.Older("0.9.0", "1.0.0"));
            Assert.IsFalse(AppVersion.Older("0.1.10", "0.1.9"));
            Assert.IsFalse(AppVersion.Older("0.1.7", "0.1.7"));
            Assert.IsFalse(AppVersion.Older("0.1.7", ""), "no suggested version, nothing to offer");
            Assert.IsFalse(AppVersion.Older("dev", "0.1.7"), "an unreadable build is never told to update");
        }

        [Test]
        public void TheSeasonPassIsOffUntilTheServerOpensIt()
        {
            var service = new FakeConfig { Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(Body)) };
            var model = new RemoteConfigModel(service);
            Assert.IsFalse(model.SeasonPass);
            _ = model.RefreshAsync("0.3.0", "*", CancellationToken.None);
            Assert.IsFalse(model.SeasonPass, "a server without the flag keeps it off");
            service.Answer = Result<RemoteConfigSnapshot>.Ok(NakamaRemoteConfigService.Parse(Body.Replace(@"""voice"":true", @"""voice"":true,""season_pass"":true")));
            _ = model.RefreshAsync("0.3.0", "*", CancellationToken.None);
            Assert.IsTrue(model.SeasonPass);
        }
    }
}
