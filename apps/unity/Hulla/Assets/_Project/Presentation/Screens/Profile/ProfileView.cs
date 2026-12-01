using System;
using System.Collections.Generic;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Account;
using Hulla.Presentation.TableKit;
using Hulla.Presentation.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Profile
{
    /// <summary>
    /// The player's own profile (design: Profile), something to show rather than a form: the face with
    /// its frame, name, handle, level and title on one card; the friend code with Share; four stat
    /// tiles; a row of medals with See all; the ranked line. The pencil opens the edit sheet with the
    /// name, handle and bio fields.
    /// </summary>
    public sealed class ProfileView : IDisposable
    {
        private readonly ProfileViewModel _model;
        private readonly VisualElement _root;
        private readonly Label _code;
        private readonly Label _stats;
        private readonly TextField _name;
        private readonly TextField _handle;
        private readonly TextField _bio;
        private readonly Label _status;
        private readonly Button _copy;
        private readonly Button _save;
        private readonly VisualElement _fields;
        private readonly VisualElement _face;
        private readonly Label _faceInitial;
        private readonly Label _displayName;
        private readonly Label _line;
        private readonly VisualElement _tiles;
        private readonly VisualElement _medals;
        private readonly Label _medalsTitle;
        private readonly Label _ranked;
        private bool _filled;

        public ProfileView(VisualElement root, ProfileViewModel model, Action back, Action<string, string, string> save, Action? openAchievements = null)
        {
            _model = model;
            _root = root;
            root.Q<Label>("title").text = UiText.Profile;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            root.Q<Label>("code-label").text = UiText.YourFriendCode;
            _code = root.Q<Label>("code");
            _copy = root.Q<Button>("copy");
            _copy.text = "";
            _copy.tooltip = UiText.Share;
            _copy.clicked += () =>
            {
                if (ShareCode != null)
                {
                    ShareCode();
                    return;
                }

                GUIUtility.systemCopyBuffer = _code.text;
            };
            _stats = root.Q<Label>("stats");
            var achievements = root.Q<Button>("achievements");
            achievements.text = UiText.SeeAll;
            achievements.clicked += () => openAchievements?.Invoke();
            achievements.style.display = openAchievements == null ? DisplayStyle.None : DisplayStyle.Flex;
            _face = root.Q<VisualElement>("face");
            _faceInitial = root.Q<Label>("face-initial");
            _displayName = root.Q<Label>("display-name");
            _line = root.Q<Label>("profile-line");
            _tiles = root.Q<VisualElement>("tiles");
            _medals = root.Q<VisualElement>("medals");
            _medalsTitle = root.Q<Label>("medals-title");
            _ranked = root.Q<Label>("ranked-line");
            _fields = root.Q<VisualElement>("edit-fields");
            _name = root.Q<TextField>("name");
            _name.label = UiText.DisplayNameLabel;
            _name.maxLength = 16;
            _handle = root.Q<TextField>("handle");
            _handle.label = UiText.HandleLabel;
            _handle.maxLength = 16;
            _bio = root.Q<TextField>("bio");
            _bio.label = UiText.BioLabel;
            _bio.maxLength = 60;
            _status = root.Q<Label>("status");
            _save = root.Q<Button>("save");
            _save.text = UiText.Save;
            _save.clicked += () => save(_name.value, _handle.value, _bio.value);
            var edit = root.Q<Button>("edit");
            edit.text = "";
            edit.tooltip = UiText.EditProfile;
            edit.clicked += OpenEdit;
            _model.Changed += Refresh;
            Refresh();
        }

        public void Dispose() => _model.Changed -= Refresh;

        /// <summary>Shares the friend code (the share sheet holds Copy); null copies it instead.</summary>
        public Action? ShareCode { get; set; }

        /// <summary>Loads the profile again when it could not be read; null hides Retry.</summary>
        public Action? Retry { get; set; }

        /// <summary>The player's level for the card; null leaves it out.</summary>
        public Func<long?>? Level { get; set; }

        /// <summary>Achievements unlocked and in all, and whether each of the first five is unlocked.</summary>
        public Func<(int Unlocked, int Total, IReadOnlyList<bool> First)?>? Medals { get; set; }

        /// <summary>"Ranked · Silver II" or similar; null hides the line.</summary>
        public Func<string?>? RankedText { get; set; }

        /// <summary>The face when the card carries none (the account's starting avatar).</summary>
        public string? FallbackAvatar { get; set; }

        /// <summary>Draws again, for when the level, medals or ranked line arrive after the card.</summary>
        public void Redraw()
        {
            Refresh();
            DrawAccount();
        }

        /// <summary>Keep your progress (sign-in buttons) for a guest, or Signed in with … and Manage.</summary>
        public void ShowAccount(AccountOptions options)
        {
            _account = options;
            DrawAccount();
        }

        private AccountOptions? _account;

        private void DrawAccount()
        {
            var host = _root.Q<VisualElement>("account");
            if (_account == null || host == null)
            {
                return;
            }

            AccountPanel.Build(host, _account);
        }

        private void Refresh()
        {
            var card = _model.Card;
            if (card != null)
            {
                _code.text = card.FriendCode;
                _stats.text = Strings.Format(UiText.StatsLine, card.Rounds, card.Escapes, card.Bhabhis, card.ThullasGiven);
                _displayName.text = card.DisplayName;
                AvatarArt.Apply(_face, _faceInitial, card.Avatar ?? FallbackAvatar, card.DisplayName, _model.Photo);
                DrawPhotoBlock();
                var level = Level?.Invoke();
                _line.text = level == null
                    ? "@" + card.Handle
                    : card.Title != null
                        ? Strings.Format(UiText.ProfileLineTitle, card.Handle, level, UiText.TitleName(card.Title))
                        : Strings.Format(UiText.ProfileLine, card.Handle, level);
                _tiles.Clear();
                DrawGames(card.Rung != null);
                if (_rung && card.Rung is { } rung)
                {
                    Tile(rung.Deals.ToString("N0", Strings.Culture), UiText.RungStatDeals, false);
                    Tile(Strings.Format(UiText.Percent, Hulla.Application.Social.RungCard.Percent(rung.DealsWon, rung.Deals)), UiText.RungStatDealsWon, false);
                    Tile(rung.BazisWon.ToString("N0", Strings.Culture), UiText.RungStatBazisWon, false);
                    Tile(rung.Courts.ToString("N0", Strings.Culture), UiText.RungStatCourts, false);
                }
                else
                {
                    Tile(card.Rounds, UiText.StatRounds, false);
                    Tile(card.Escapes, UiText.StatEscapes, false);
                    Tile(card.ThullasGiven, UiText.StatThullas, false);
                    Tile(card.Bhabhis, UiText.StatBhabhi, true);
                }
                if (!_filled)
                {
                    _filled = true;
                    _name.value = card.DisplayName;
                    _handle.value = card.Handle;
                    _bio.value = card.Bio;
                }
            }

            var medals = Medals?.Invoke();
            _medals.Clear();
            _medalsTitle.text = medals is { } m ? Strings.Format(UiText.AchievementsOf, m.Unlocked, m.Total) : UiText.Achievements;
            if (medals is { } list)
            {
                foreach (var unlocked in list.First)
                {
                    var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                    tile.AddToClassList("profile__medal");
                    tile.EnableInClassList("profile__medal--locked", !unlocked);
                    _medals.Add(tile);
                }
            }

            var ranked = RankedText?.Invoke();
            _ranked.text = ranked ?? "";
            _ranked.style.display = string.IsNullOrEmpty(ranked) ? DisplayStyle.None : DisplayStyle.Flex;
            if (card == null && _model.ErrorCode != null)
            {
                // Nothing to show yet: the error sits where the stats go, with Retry (GDD 14.13).
                _tiles.Clear();
                ListState.Error(_tiles, _model.ErrorCode, Retry);
                _status.text = "";
                return;
            }

            _status.text = _model.ErrorCode != null ? UiText.Error(_model.ErrorCode) : _model.Saved ? UiText.Saved : "";
        }

        private bool _rung;
        private VisualElement? _games;

        /// <summary>Which game's numbers show; the switch appears once the player has Rung numbers.</summary>
        public bool ShowsRung => _rung;

        private void DrawGames(bool both)
        {
            if (_games == null)
            {
                _games = new VisualElement { name = "stat-games" };
                _games.AddToClassList("mini-seg");
                _games.AddToClassList("game-pick");
                _games.Add(GameItem("stats-thulla", UiText.GameThulla, false));
                _games.Add(GameItem("stats-rung", UiText.GameRung, true));
                _tiles.parent.Insert(_tiles.parent.IndexOf(_tiles), _games);
            }

            _rung &= both;
            _games.style.display = both ? DisplayStyle.Flex : DisplayStyle.None;
            _games.Q<Button>("stats-thulla").EnableInClassList("mini-seg__item--on", !_rung);
            _games.Q<Button>("stats-rung").EnableInClassList("mini-seg__item--on", _rung);
        }

        private Button GameItem(string name, string label, bool rung)
        {
            var item = new Button(() =>
            {
                _rung = rung;
                Refresh();
            }) { name = name, text = label };
            item.AddToClassList("mini-seg__item");
            return item;
        }

        private void Tile(long value, string label, bool red) => Tile(value.ToString("N0", Strings.Culture), label, red);

        private void Tile(string value, string label, bool red)
        {
            var tile = new VisualElement();
            tile.AddToClassList("profile__tile");
            var number = new Label(value);
            number.AddToClassList("profile__tile-number");
            number.EnableInClassList("profile__tile-number--red", red);
            tile.Add(number);
            var name = new Label(label);
            name.AddToClassList("profile__tile-label");
            tile.Add(name);
            _tiles.Add(tile);
        }

        /// <summary>The preset faces in a row (playtest, 1 Dec: players wanted to change their picture); the current one ringed.</summary>
        private VisualElement AvatarPicker()
        {
            var row = new VisualElement { name = "avatar-picker" };
            row.AddToClassList("avatar-picker");
            // With a photo on, the photo is the ringed choice and the faces are what others see instead.
            var current = _model.Photo != null ? null : _model.Avatar ?? FallbackAvatar;
            if (_model.Photo is { } photo)
            {
                var mine = new VisualElement { name = "avatar-photo" };
                mine.AddToClassList("avatar-picker__tile");
                mine.AddToClassList("avatar-picker__tile--on");
                var photoFace = new VisualElement { pickingMode = PickingMode.Ignore };
                photoFace.AddToClassList("seat__avatar");
                photoFace.AddToClassList("avatar-picker__face");
                var photoInitial = new Label { pickingMode = PickingMode.Ignore };
                photoFace.Add(photoInitial);
                AvatarArt.Apply(photoFace, photoInitial, _model.Avatar ?? FallbackAvatar, "", photo);
                mine.Add(photoFace);
                row.Add(mine);
            }

            foreach (var id in AvatarArt.Ids)
            {
                var avatar = id;
                var tile = new Button { name = "avatar-" + id, text = "" };
                tile.AddToClassList("avatar-picker__tile");
                tile.EnableInClassList("avatar-picker__tile--on", id == current);
                var face = new VisualElement { pickingMode = PickingMode.Ignore };
                face.AddToClassList("seat__avatar");
                face.AddToClassList("avatar-picker__face");
                var initial = new Label { pickingMode = PickingMode.Ignore };
                face.Add(initial);
                AvatarArt.Apply(face, initial, id, "");
                tile.Add(face);
                tile.clicked += () =>
                {
                    foreach (var other in row.Children())
                    {
                        other.EnableInClassList("avatar-picker__tile--on", other == tile);
                    }

                    PickAvatar?.Invoke(avatar);
                };
                row.Add(tile);
            }

            return row;
        }

        /// <summary>Saves the picked face; set by the flow, which owns the save.</summary>
        public System.Action<string>? PickAvatar { get; set; }

        /// <summary>Opens the phone's gallery for a photo (OQ-074); null hides the button.</summary>
        public Action? ChoosePhoto { get; set; }

        /// <summary>Uses the linked account's picture as the photo; null hides those buttons.</summary>
        public Action<Hulla.Application.Services.SocialProvider>? UseSocialPicture { get; set; }

        /// <summary>The linked providers that have a picture to offer (Facebook, Google), in the order shown.</summary>
        public Func<IReadOnlyList<Hulla.Application.Services.SocialProvider>>? SocialPictureProviders { get; set; }

        /// <summary>Back to the preset face; set by the flow.</summary>
        public Action? RemovePhoto { get; set; }

        private VisualElement? _photoBlock;

        /// <summary>
        /// The photo buttons under the faces (OQ-074): choose one, use a linked account's picture, remove it,
        /// and a line on who sees it. Redrawn when the profile changes, so Remove follows the photo.
        /// </summary>
        private void DrawPhotoBlock()
        {
            if (_photoBlock == null || _photoBlock.panel == null)
            {
                return;
            }

            _photoBlock.Clear();
            _photoBlock.Add(AvatarPicker());
            if (ChoosePhoto == null && UseSocialPicture == null)
            {
                return;
            }

            var saving = _model.SavingPhoto;
            if (ChoosePhoto != null)
            {
                var choose = Sheet.Button(UiText.PhotoChoose, () => ChoosePhoto?.Invoke());
                choose.name = "photo-choose";
                choose.SetEnabled(!saving);
                _photoBlock.Add(choose);
            }

            if (UseSocialPicture != null && SocialPictureProviders != null)
            {
                foreach (var provider in SocialPictureProviders())
                {
                    var which = provider;
                    var text = which == Hulla.Application.Services.SocialProvider.Facebook ? UiText.PhotoFacebook : UiText.PhotoGoogle;
                    var use = Sheet.Button(text, () => UseSocialPicture?.Invoke(which));
                    use.name = which == Hulla.Application.Services.SocialProvider.Facebook ? "photo-facebook" : "photo-google";
                    use.SetEnabled(!saving);
                    _photoBlock.Add(use);
                }
            }

            if (_model.Photo != null)
            {
                var remove = Sheet.Button(UiText.PhotoRemove, () => RemovePhoto?.Invoke(), "danger");
                remove.name = "photo-remove";
                remove.SetEnabled(!saving);
                _photoBlock.Add(remove);
            }

            var note = _model.PhotoHidden ? UiText.PhotoHidden : saving ? UiText.PhotoSaving : UiText.PhotoWho;
            _photoBlock.Add(Sheet.Line(note, "edit-profile__rule"));
        }

        /// <summary>The edit sheet (design: Edit profile): the fields move into the sheet and back when it closes.</summary>
        private void OpenEdit()
        {
            var panel = Sheet.Open(_root, UiText.EditProfile, () =>
            {
                _fields.Add(_name);
                _fields.Add(_handle);
                _fields.Add(_bio);
                _fields.Add(_save);
                _fields.Add(_status);
            });
            panel.AddToClassList("edit-profile");
            panel.Add(Sheet.Line(UiText.ChoosePicture, "edit-profile__rule"));
            _photoBlock = new VisualElement { name = "photo-block" };
            _photoBlock.AddToClassList("photo-block");
            panel.Add(_photoBlock);
            DrawPhotoBlock();
            panel.Add(_name);
            panel.Add(_handle);
            panel.Add(Sheet.Line(UiText.HandleRule, "edit-profile__rule"));
            panel.Add(_bio);
            panel.Add(_save);
            panel.Add(_status);
        }
    }
}
