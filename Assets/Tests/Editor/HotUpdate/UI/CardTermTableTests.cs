using System;
using System.IO;
using System.Linq;
using AChen.CardAuthoring;
using AChen.Duel.Core;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class CardTermTableTests
{
    [Test]
    public void CompilerOptionsRetainTheirKeysAndHaveChineseLabels()
    {
        var table = CardTermTable.Load();
        void Check(string section, string[] values)
        {
            var originals = values.ToArray();
            var labels = table.Labels(section, values);
            CollectionAssert.AreEqual(originals, values);
            for (int i = 0; i < originals.Length; i++)
            {
                string prefix = originals[i] + "（";
                Assert.That(labels[i], Does.StartWith(prefix).And.EndWith("）"), section);
                Assert.That(labels[i].Substring(prefix.Length), Does.Match("[一-龥]"), labels[i]);
            }
        }
        foreach (var section in new[] { "Kind", "Trigger", "Zones", "Subject", "Filter", "ValueFrom", "Condition",
                     "Duration", "Conditions", "Costs", "Targets", "Actions", "Continuous" })
            Check(section, AtomCompiler.Operations(section));
        Check("Procedure", SummonProcedure.Operations());
        Check("Method", Enum.GetNames(typeof(SummonMethod)));
        Check("Phase", Enum.GetNames(typeof(DuelPhase)));
        Check("CardDisplayContext", Enum.GetNames(typeof(CardDisplayContext)));
    }

    [Test]
    public void CardFiltersAndChainFiltersUseTheirOwnOperators()
    {
        var table = CardTermTable.Load();
        Assert.AreNotEqual(table.Label("Zones", "Monster"), table.Label("Filter", "Monster"));
        Assert.AreNotEqual(table.Label("Actions", "Draw"), table.Label(CardTermTable.FilterSection("SkipPhase"), "Draw"));
        Assert.That(table.Label("Filter", "Monster;Level>=7|Id=09411399"),
            Does.StartWith("Monster;Level>=7|Id=09411399（").And.Contain("且").And.Contain("或").And.EndWith("09411399）"));
        Assert.That(table.Label(CardTermTable.FilterSection("ChainAny"), "AddFromDeckToHand;SendDeckToGraveyard"), Does.Contain("或"));
        Assert.That(table.Label(CardTermTable.FilterSection("ChainResponse"), "Opponent;Monster"), Does.Contain("且"));
    }

    [Test]
    public void ExistingProgramsDisplayLabelsWithoutChangingSerializedValues()
    {
        var table = CardTermTable.Load();
        foreach (string path in Directory.EnumerateFiles("GameConfig/Effects", "*.json"))
        {
            var file = JsonConvert.DeserializeObject<AtomFile>(File.ReadAllText(path));
            var before = JsonConvert.SerializeObject(file);
            foreach (var p in file.programs)
            foreach (var node in p.Conditions.Concat(p.Costs).Concat(p.Targets).Concat(p.Actions))
            {
                void Check(string section, string raw)
                {
                    if (raw.Any(char.IsLetter))
                        Assert.That(table.Label(section, raw), Does.StartWith(raw + "（"), path + " " + node.Op);
                }
                Check(CardTermTable.FilterSection(node.Op), node.Filter);
                Check("ValueFrom", node.ValueFrom);
                Check("Subject", node.Subject);
                Check("Condition", node.Condition);
                Check("Duration", node.Duration);
            }
            Assert.AreEqual(before, JsonConvert.SerializeObject(file), path);
        }
    }

    [Test]
    public void EditingTheAssetInvalidatesPreviouslyDrawnLabels()
    {
        var table = UnityEngine.Object.Instantiate(CardTermTable.Load());
        try
        {
            using var serialized = new SerializedObject(table);
            var group = serialized.FindProperty("m_Groups").GetArrayElementAtIndex(0);
            var first = group.FindPropertyRelative("Terms").GetArrayElementAtIndex(0);
            string section = group.FindPropertyRelative("Key").stringValue;
            string key = first.FindPropertyRelative("English").stringValue;
            table.Label(section, key);
            first.FindPropertyRelative("Chinese").stringValue = "修改译名";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreEqual(key + "（修改译名）", table.Label(section, key));
        }
        finally { UnityEngine.Object.DestroyImmediate(table); }
    }
}
