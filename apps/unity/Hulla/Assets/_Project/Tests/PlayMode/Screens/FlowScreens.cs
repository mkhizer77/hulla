#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Hulla.Application.Settings;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Friends;
using Hulla.Presentation.Screens.Settings;
using Hulla.Presentation.Share;
using Hulla.Presentation.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// Renders of the first-launch age question, Settings without the tick, Friends with offline invites
    /// and the confirm sheets. Explicit: <c>-testFilter Hulla.Screens.Tests.FlowScreens.Render</c>, folder in HULLA_SNAPSHOT_OUT.
    /// </summary>
    public sealed class FlowScreens
    {
        private static ScreenCatalog Catalog => AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");

        private static VisualElement Screen(VisualElement root, VisualTreeAsset asset)
        {
            ScreenCases.Skin(root, TableSkin.Basant);
            var screen = asset.Instantiate();
            screen.style.flexGrow = 1;
            root.Add(screen);
            if (screen.Q(className: "screen") is { } face)
            {
                Hulla.Presentation.Theme.AmbientLayer.Decorate(face, TableSkin.Basant, false);
            }

            return screen;
        }

        private sealed class MemoryStore : ISettingsStore
        {
            private readonly System.Collections.Generic.Dictionary<string, int> _values = new System.Collections.Generic.Dictionary<string, int>();

            public int GetInt(string key, int fallback) => _values.TryGetValue(key, out var v) ? v : fallback;

            public void SetInt(string key, int value) => _values[key] = value;

            public void Save()
            {
            }
        }

        private static Label Line(string text, string cls)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            return label;
        }

        [UnityTest, Explicit]
        public IEnumerator Render()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            var folder = Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_OUT") ?? "Temp";
            var cases = new (string Name, Action<VisualElement> Build)[]
            {
                ("flow-age", root =>
                {
                    ScreenCases.Skin(root, TableSkin.Basant);
                    var (overlay, plate) = ShellView.Gate(UiText.AgeTitle);
                    plate.Add(Line(UiText.AgeLine, "gate__line"));
                    foreach (var answer in new[] { UiText.AgeTeen, UiText.AgeAdult })
                    {
                        var go = new Button { text = answer };
                        go.AddToClassList("gate__go");
                        go.AddToClassList("gate__go--answer");
                        plate.Add(go);
                    }

                    var under = new Button { text = UiText.AgeUnder };
                    under.AddToClassList("gate__link");
                    plate.Add(under);
                    root.Add(overlay);
                }),
                ("flow-age-confirm", root =>
                {
                    ScreenCases.Skin(root, TableSkin.Basant);
                    var (overlay, plate) = ShellView.Gate(UiText.AgeConfirmUnder);
                    var row = new VisualElement();
                    row.AddToClassList("gate__row");
                    var change = new Button { text = UiText.AgeChange };
                    change.AddToClassList("gate__small");
                    row.Add(change);
                    plate.Add(row);
                    var yes = new Button { text = UiText.AgeConfirmYes };
                    yes.AddToClassList("gate__go");
                    plate.Add(yes);
                    root.Add(overlay);
                }),
                ("flow-settings", root =>
                {
                    var screen = Screen(root, Catalog.Settings!);
                    _ = new SettingsView(screen, new SettingsModel(new MemoryStore()), () => { });
                }),
                ("flow-friends", root =>
                {
                    var screen = Screen(root, Catalog.Friends!);
                    var model = new FriendsViewModel(new Fakes.Social { WithOffline = true });
                    _ = new FriendsView(screen, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { })) { InviteToMine = _ => { } };
                    _ = model.RefreshAsync(default);
                }),
                ("flow-friend-offline-sheet", root =>
                {
                    var screen = Screen(root, Catalog.Friends!);
                    var model = new FriendsViewModel(new Fakes.Social { WithOffline = true });
                    var view = new FriendsView(screen, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { })) { InviteToMine = _ => { } };
                    _ = model.RefreshAsync(default);
                    view.OpenPlayer("3");
                }),
                ("flow-block-confirm", root =>
                {
                    var screen = Screen(root, Catalog.Friends!);
                    var model = new FriendsViewModel(new Fakes.Social());
                    _ = new FriendsView(screen, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { }));
                    _ = model.RefreshAsync(default);
                    Sheet.Confirm(screen, Strings.Format(UiText.BlockAsk, "Ayesha"), UiText.BlockAskLine, UiText.Cancel, UiText.Block, () => { });
                }),
            };
            foreach (var (name, build) in cases)
            {
                var task = CardRenderer.RenderAsync(settings, 1080, 2400, build);
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted) yield return null;
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), awaiter.GetResult());
            }
        }
    }
}
#endif
