using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class UIPoolTestItem : MonoBehaviour, IUIPoolItem
{
    public int Value;
    public void ResetForPool() => Value = 0;
}

public sealed class UIPoolManagerTests
{
    GameObject root, storage;
    UIPoolSettings settings;
    UIPoolManager manager;
    double time;
    readonly List<UIPoolManager.Snapshot> rows = new();
    readonly List<UIPoolManager.PoolEvent> events = new();

    [SetUp]
    public void SetUp()
    {
        time = 0;
        root = new GameObject("Screen");
        storage = new GameObject("Idle");
        storage.SetActive(false);
        settings = ScriptableObject.CreateInstance<UIPoolSettings>();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(root);
        Object.DestroyImmediate(storage);
        Object.DestroyImmediate(settings);
    }

    UIPoolTestItem Prefab(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform);
        return go.AddComponent<UIPoolTestItem>();
    }

    void StartPool() => manager = new UIPoolManager(settings, storage.transform, () => time);
    UIPoolLease<UIPoolTestItem> Rent(UIPoolTestItem prefab) => manager.Rent(prefab, root.transform);
    UIPoolManager.Snapshot Row(string key)
    {
        manager.ReadSnapshots(rows, events);
        return rows.Single(x => x.Key == key);
    }
    void Round(UIPoolTestItem prefab, int count)
    {
        var leases = Enumerable.Range(0, count).Select(_ => Rent(prefab)).ToList();
        foreach (var lease in leases) lease.Dispose();
    }

    [Test]
    public void ReopenCountsOnlyFullRoundsAndConsumesEachLeaseOnce()
    {
        StartPool();
        var prefab = Prefab("card");
        var a = Rent(prefab);
        var b = Rent(prefab);
        a.Item.Value = 42;
        a.Dispose();
        time = 1000;
        manager.Sweep();
        Assert.AreEqual(1, Row("card").Active);
        Assert.AreEqual(1, Row("card").Free);
        var c = Rent(prefab);
        Assert.AreSame(a.Item, c.Item);
        Assert.AreEqual(0, c.Item.Value);
        a.Dispose();
        Assert.AreEqual(2, Row("card").Active);
        Assert.AreEqual(1, Row("card").Rounds);
        b.Dispose();
        c.Dispose();
        Assert.AreEqual(1, Row("card").Free);
        time += 30;
        Round(prefab, 24);
        Assert.AreEqual(UIPoolState.Hot, Row("card").State);
        Assert.AreEqual(12, Row("card").Free);
        Assert.AreEqual(24, Row("card").Peak);
    }

    [Test]
    public void WeightedIntervalStopsOnBorrowThenCatchesUpAndExpiresFromFinalReturn()
    {
        settings.defaults.maxIdle = 16;
        settings.defaults.sampleLimit = 4;
        StartPool();
        var prefab = Prefab("pack");
        Round(prefab, 16);
        foreach (int gap in new[] { 80, 10, 70, 20, 30 })
        {
            time += gap;
            Round(prefab, 16);
        }
        Assert.AreEqual(4, Row("pack").Samples);
        Assert.AreEqual(36, Row("pack").Period, .001);
        time = Row("pack").NextTrim;
        manager.Sweep();
        Assert.AreEqual(8, Row("pack").Free);
        time += 4;
        var active = Rent(prefab);
        time += 500;
        manager.Sweep();
        Assert.AreEqual(7, Row("pack").Free);
        active.Dispose();
        time += 2 * Row("pack").Period + .01;
        manager.Sweep();
        Assert.AreEqual(2, Row("pack").Free);
        time += Row("pack").Period;
        manager.Sweep();
        Assert.AreEqual(1, Row("pack").Free);
        Assert.AreEqual(UIPoolState.Observing, Row("pack").State);
        time = Row("pack").IdleSince + settings.defaults.idleTTL;
        manager.Sweep();
        Assert.AreEqual(0, manager.RecordCount);
        Assert.AreEqual(0, storage.transform.childCount);
    }

    [Test]
    public void FullCapacityUsesReturnOrderAndRespectsActivePinnedAndEqualPriority()
    {
        settings.maxPools = 4;
        var pinned = UITrimPolicy.Default;
        pinned.mode = UIPoolMode.Pinned;
        settings.rules.Add(new UIPoolRule { key = "pinned", policy = pinned });
        StartPool();
        Assert.AreEqual(1, manager.ResidentCount);
        var a = Rent(Prefab("active"));
        var newest = Rent(Prefab("newest"));
        var oldest = Rent(Prefab("oldest"));
        oldest.Dispose();
        newest.Dispose();
        var challenger = Prefab("challenger");
        Round(challenger, 3);
        Assert.IsFalse(Row("challenger").Resident);
        Assert.AreEqual(0, Row("challenger").Free);
        Round(challenger, 3);
        Assert.IsTrue(Row("challenger").Resident);
        Assert.AreEqual(UIPoolState.Hot, Row("challenger").State);
        Assert.IsFalse(Row("oldest").Resident);
        Assert.IsTrue(Row("newest").Resident);
        Assert.IsTrue(Row("active").Resident);
        Assert.IsTrue(Row("pinned").Resident);
        Assert.AreEqual(4, manager.ResidentCount);
        a.Dispose();
        var p = Prefab("pinned");
        Round(p, 7);
        time = pinned.defaultPeriod;
        manager.Sweep();
        Assert.AreEqual(3, Row("pinned").Free);
        time += 1000;
        manager.Sweep();
        Assert.AreEqual(1, Row("pinned").Free);
        Assert.AreEqual(1, manager.ResidentCount);
    }

    [Test]
    public void NoSlotHistoryIsBoundedAndNeverDeletesBorrowedItems()
    {
        settings.maxPools = 1;
        settings.historyLimit = 1;
        StartPool();
        var current = Prefab("current");
        Round(current, 2);
        Round(current, 2);
        var active = Rent(Prefab("in use"));
        Round(Prefab("dropped"), 1);
        var next = Prefab("next");
        Round(next, 1);
        Round(next, 1);
        Assert.AreEqual(3, manager.RecordCount);
        Assert.IsTrue(Row("current").Resident);
        Assert.IsFalse(Row("next").Resident);
        Assert.AreEqual(UIPoolState.Hot, Row("next").State);
        Assert.AreEqual(1, Row("in use").Active);
        time = settings.defaults.idleTTL;
        manager.Sweep();
        Assert.AreEqual(1, manager.RecordCount);
        active.Dispose();
        Assert.AreEqual(0, storage.transform.childCount);
    }

    [Test]
    public void HotPoolDropsLastItemWhenObservationLimitIsZero()
    {
        settings.defaults.observeLimit = 0;
        StartPool();
        var prefab = Prefab("preview");
        Round(prefab, 2);
        Assert.AreEqual(0, Row("preview").Free);
        Round(prefab, 2);
        Assert.AreEqual(2, Row("preview").Free);
        time = Row("preview").NextTrim;
        manager.Sweep();
        Assert.AreEqual(UIPoolState.Observing, Row("preview").State);
        Assert.AreEqual(0, Row("preview").Free);
        Assert.AreEqual(0, storage.transform.childCount);
    }

    [Test]
    public void NoCacheAndInvalidConfiguration()
    {
        var policy = UITrimPolicy.Default;
        policy.mode = UIPoolMode.NoCache;
        policy.sampleLimit = 0;
        settings.rules.Add(new UIPoolRule { key = "once", policy = policy });
        StartPool();
        var prefab = Prefab("once");
        Round(prefab, 2);
        Round(prefab, 2);
        Assert.AreEqual(2, Row("once").Rounds);
        Assert.AreEqual(0, Row("once").Samples);
        Assert.AreEqual(0, Row("once").Reused);
        Assert.AreEqual(0, manager.ResidentCount);
        Assert.AreEqual(0, storage.transform.childCount);
        settings.rules.Add(new UIPoolRule { key = "once" });
        Assert.Throws<ArgumentException>(StartPool);
        settings.maxPools = 0;
        settings.rules[1].key = "other";
        settings.rules[1].policy.mode = UIPoolMode.Pinned;
        Assert.Throws<ArgumentException>(StartPool);
    }

    [Test]
    public void RegularListResizesInPlaceAndPreservesOrdering()
    {
        StartPool();
        var prefab = Prefab("regular");
        var list = new UIPooledList<UIPoolTestItem>();
        list.Resize(manager, prefab, root.transform, 3);
        var first = list[0];
        list.Resize(manager, prefab, root.transform, 2);
        list.Insert(manager, prefab, root.transform, 1);
        Assert.AreSame(first, list[0]);
        Assert.Less(list[1].transform.GetSiblingIndex(), list[2].transform.GetSiblingIndex());
        Assert.AreEqual(1, Row("regular").Rounds);
        Assert.AreEqual(3, Row("regular").Created);
        list.Clear();
        Assert.AreEqual(0, Row("regular").Active);
    }
}
