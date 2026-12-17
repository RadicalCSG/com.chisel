using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Which settings chosen by icons share a row
    [TestFixture]
    public sealed class ChiselIconRowsTests
    {
        readonly Dictionary<string, Texture2D> looks = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var look in looks.Values)
                Object.DestroyImmediate(look);
            looks.Clear();
        }

        ChiselIconRows.Choice Choice(string name, string look, int count)
        {
            if (!looks.TryGetValue(look, out var texture))
                looks[look] = texture = new Texture2D(1, 1);
            return new ChiselIconRows.Choice { label = new GUIContent(name), look = texture, count = count };
        }

        // the names on each row, after a : when they are shown; every letter 5 wide
        static string[] Rows(float width, params ChiselIconRows.Choice[] choices)
        {
            return ChiselIconRows.RowsOf(choices.ToList(), width, text => text.Length * 5)
                                 .Select(row => (row.labelled ? ":" : "") + string.Join(" ", row.choices.Select(i => choices[i].label.text)))
                                 .ToArray();
        }

        [Test]
        public void SettingsWithIconsOfTheirOwn_ShareARow()
        {
            Assert.That(Rows(275, Choice("Type", "type", 3), Choice("Outline", "outline", 2), Choice("Smoothing", "ball", 2)),
                        Is.EqualTo(new[] { "Type Outline Smoothing" }));
        }

        [Test]
        public void OneAlone_KeepsItsName()
        {
            Assert.That(Rows(275, Choice("Type", "type", 3)), Is.EqualTo(new[] { ":Type" }));
        }

        [Test]
        public void WhatDoesntFit_GoesOnTheNextRow()
        {
            Assert.That(Rows(275, Choice("A", "a", 5), Choice("B", "b", 5), Choice("C", "c", 3), Choice("D", "d", 2)),
                        Is.EqualTo(new[] { "A B", "C D" }));
        }

        // the same icons twice: only their names tell them apart
        [Test]
        public void SettingsWithTheSameIcons_AreNamed()
        {
            Assert.That(Rows(275, Choice("End", "top", 3), Choice("Left", "rail", 4), Choice("Center", "center", 3), Choice("Right", "rail", 4)),
                        Is.EqualTo(new[] { "End Center", ":Left Right" }));
            Assert.That(Rows(275, Choice("Start", "rail", 4), Choice("End", "rail", 4), Choice("Inner", "rail", 4)),
                        Is.EqualTo(new[] { ":Start End", ":Inner" }));
        }
    }
}
