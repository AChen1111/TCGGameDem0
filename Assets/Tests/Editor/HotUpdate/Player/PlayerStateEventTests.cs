using System;
using System.Collections.Generic;
using AChen.Events;
using AChen.Networking;
using AChen.Player;
using NUnit.Framework;

public sealed class PlayerStateEventTests
{
    [Test]
    public void Gold_change_does_not_notify_profile_or_inventory_views()
    {
        Guid id = Guid.NewGuid();
        using (var recorder = new Recorder())
        {
            Publish(CreatePlayer(id, 100), CreatePlayer(id, 200));
            CollectionAssert.AreEqual(new[] { "gold" }, recorder.Events);
        }
    }

    [Test]
    public void Avatar_purchase_does_not_notify_wallpaper_or_avatar_display()
    {
        Guid id = Guid.NewGuid();
        using (var recorder = new Recorder())
        {
            Publish(CreatePlayer(id, 100), CreatePlayer(id, 80, new[] { 1, 2 }));
            CollectionAssert.AreEqual(new[] { "gold", "ownedAvatars" }, recorder.Events);
        }
    }

    [Test]
    public void Account_switch_replays_equal_values_and_logout_clears_all_views()
    {
        PlayerData first = CreatePlayer(Guid.NewGuid(), 100);
        PlayerData second = CreatePlayer(Guid.NewGuid(), 100);
        string[] expected = { "ur", "gold", "nickname", "avatar", "background", "avatarFrame", "ownedAvatarFrames", "ownedAvatars", "ownedWallpapers", "ownedCards" };
        using (var recorder = new Recorder())
        {
            Publish(first, second);
            CollectionAssert.AreEqual(expected, recorder.Events);
            recorder.Events.Clear();
            Publish(second, null);
            CollectionAssert.AreEqual(expected, recorder.Events);
        }
    }

    [Test]
    public void Unchanged_snapshot_does_not_refresh_field_subscribers()
    {
        Guid id = Guid.NewGuid();
        using (var recorder = new Recorder())
        {
            Publish(CreatePlayer(id, 100), CreatePlayer(id, 100));
            Assert.IsEmpty(recorder.Events);
        }
    }

    [Test]
    public void Frame_purchase_and_equipment_notify_separate_subscribers()
    {
        Guid id = Guid.NewGuid();
        using (var recorder = new Recorder())
        {
            var purchased = CreatePlayer(id, 500, frames: new[] { 1030001, 1030002 });
            Publish(CreatePlayer(id, 1000), purchased);
            CollectionAssert.AreEqual(new[] { "gold", "ownedAvatarFrames" }, recorder.Events);
            recorder.Events.Clear();
            Publish(purchased, CreatePlayer(id, 500, frame: 1030002, frames: new[] { 1030001, 1030002 }));
            CollectionAssert.AreEqual(new[] { "avatarFrame" }, recorder.Events);
        }
    }

    [Test]
    public void Ur_change_only_refreshes_ur_subscribers()
    {
        Guid id = Guid.NewGuid();
        using (var recorder = new Recorder())
        {
            Publish(CreatePlayer(id, 100, ur: 30), CreatePlayer(id, 100, ur: 40));
            CollectionAssert.AreEqual(new[] { "ur" }, recorder.Events);
        }
    }

    [Test]
    public void Artwork_unlock_on_unchanged_card_counts_refreshes_the_inventory()
    {
        var id = Guid.NewGuid();
        using var recorder = new Recorder();
        Publish(CreatePlayer(id, 100), CreatePlayer(id, 100, arts: new[] { "14558128" }));
        CollectionAssert.AreEqual(new[] { "ownedCards" }, recorder.Events);
    }

    static PlayerData CreatePlayer(Guid id, long gold, int[] avatars = null, int frame = 1030001, int[] frames = null, long ur = 0, string[] arts = null)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new PlayerData(id, "player", 1, avatars ?? new[] { 1 }, 10, new[] { 10 },
            Array.Empty<OwnedCardData>(), gold, 1L, now, now, frame, frames ?? new[] { 1030001 }, ur, arts);
    }

    static void Publish(PlayerData previous, PlayerData current) =>
        PlayerChangePublisher.Publish(previous, current);

    sealed class Recorder : IDisposable
    {
        public readonly List<string> Events = new List<string>();

        public Recorder()
        {
            EventCenter.AddListener(GameEvent.PlayerUrChanged, Ur);
            EventCenter.AddListener(GameEvent.PlayerGoldChanged, Gold);
            EventCenter.AddListener(GameEvent.PlayerNicknameChanged, Nickname);
            EventCenter.AddListener(GameEvent.PlayerAvatarChanged, Avatar);
            EventCenter.AddListener(GameEvent.PlayerAvatarFrameChanged, Frame);
            EventCenter.AddListener(GameEvent.PlayerOwnedAvatarFramesChanged, Frames);
            EventCenter.AddListener(GameEvent.PlayerBackgroundChanged, Background);
            EventCenter.AddListener(GameEvent.PlayerOwnedAvatarsChanged, Avatars);
            EventCenter.AddListener(GameEvent.PlayerOwnedWallpapersChanged, Wallpapers);
            EventCenter.AddListener(GameEvent.PlayerOwnedCardsChanged, Cards);
        }

        public void Dispose()
        {
            EventCenter.RemoveListener(GameEvent.PlayerUrChanged, Ur);
            EventCenter.RemoveListener(GameEvent.PlayerGoldChanged, Gold);
            EventCenter.RemoveListener(GameEvent.PlayerNicknameChanged, Nickname);
            EventCenter.RemoveListener(GameEvent.PlayerAvatarChanged, Avatar);
            EventCenter.RemoveListener(GameEvent.PlayerAvatarFrameChanged, Frame);
            EventCenter.RemoveListener(GameEvent.PlayerOwnedAvatarFramesChanged, Frames);
            EventCenter.RemoveListener(GameEvent.PlayerBackgroundChanged, Background);
            EventCenter.RemoveListener(GameEvent.PlayerOwnedAvatarsChanged, Avatars);
            EventCenter.RemoveListener(GameEvent.PlayerOwnedWallpapersChanged, Wallpapers);
            EventCenter.RemoveListener(GameEvent.PlayerOwnedCardsChanged, Cards);
        }

        void Ur(long? value) => Events.Add("ur");
        void Gold(long? value) => Events.Add("gold");
        void Nickname(Guid? id, string value) => Events.Add("nickname");
        void Avatar(int? value) => Events.Add("avatar");
        void Frame(int? value) => Events.Add("avatarFrame");
        void Frames(PlayerData value) => Events.Add("ownedAvatarFrames");
        void Background(int? value) => Events.Add("background");
        void Avatars(PlayerData value) => Events.Add("ownedAvatars");
        void Wallpapers(PlayerData value) => Events.Add("ownedWallpapers");
        void Cards(PlayerData value) => Events.Add("ownedCards");
    }
}
