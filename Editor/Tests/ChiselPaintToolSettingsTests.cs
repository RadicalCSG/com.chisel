using Chisel.Components;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class ChiselPaintToolSettingsTests
    {
        // the brush's settings as they were, put back after each test
        TestPreferences      preferences;
        string               modeName;
        ChiselPaintOperation operation;
        Color                color;
        float                value, radius, strength, hardness;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            modeName  = ChiselPaintTool.s_ModeName;
            operation = ChiselPaintTool.s_Operation;
            color     = ChiselPaintTool.s_Color;
            value     = ChiselPaintTool.s_Value;
            radius    = ChiselPaintTool.s_Radius;
            strength  = ChiselPaintTool.s_Strength;
            hardness  = ChiselPaintTool.s_Hardness;
        }

        [TearDown]
        public void TearDown()
        {
            preferences?.Dispose();
            ChiselPaintTool.s_ModeName  = modeName;
            ChiselPaintTool.s_Operation = operation;
            ChiselPaintTool.s_Color     = color;
            ChiselPaintTool.s_Value     = value;
            ChiselPaintTool.s_Radius    = radius;
            ChiselPaintTool.s_Strength  = strength;
            ChiselPaintTool.s_Hardness  = hardness;
        }

        // A domain reload puts the statics back; the tool reads its settings again after one
        [Test]
        public void TheBrushSettings_AreTheSameAfterAReload()
        {
            var expectedColor = new Color(0.123f, 0.456f, 0.789f, 0.5f);
            ChiselPaintTool.s_ModeName  = "Wetness";
            ChiselPaintTool.s_Operation = ChiselPaintOperation.Smooth;
            ChiselPaintTool.s_Color     = expectedColor;
            ChiselPaintTool.s_Value     = 0.25f;
            ChiselPaintTool.s_Radius    = 1.75f;
            ChiselPaintTool.s_Strength  = 0.3f;
            ChiselPaintTool.s_Hardness  = 0.9f;
            ChiselPaintTool.SaveSettings();

            ChiselPaintTool.ResetSettings();
            Assert.That(ChiselPaintTool.s_Color, Is.Not.EqualTo(expectedColor), "the reset didn't put the color back");
            ChiselPaintTool.LoadSettings();

            Assert.That(ChiselPaintTool.s_Color,     Is.EqualTo(expectedColor));
            Assert.That(ChiselPaintTool.s_ModeName,  Is.EqualTo("Wetness"));
            Assert.That(ChiselPaintTool.s_Operation, Is.EqualTo(ChiselPaintOperation.Smooth));
            Assert.That(ChiselPaintTool.s_Value,     Is.EqualTo(0.25f));
            Assert.That(ChiselPaintTool.s_Radius,    Is.EqualTo(1.75f));
            Assert.That(ChiselPaintTool.s_Strength,  Is.EqualTo(0.3f));
            Assert.That(ChiselPaintTool.s_Hardness,  Is.EqualTo(0.9f));
        }

        // Nothing saved yet: the tool starts at its defaults
        [Test]
        public void WithNothingSaved_TheBrushStartsAtItsDefaults()
        {
            ChiselPaintTool.ResetSettings();
            ChiselPaintTool.LoadSettings();

            Assert.That(ChiselPaintTool.s_Color,     Is.EqualTo(Color.red));
            Assert.That(string.IsNullOrEmpty(ChiselPaintTool.s_ModeName), Is.True);
            Assert.That(ChiselPaintTool.s_Operation, Is.EqualTo(ChiselPaintOperation.Paint));
            Assert.That(ChiselPaintTool.s_Radius,    Is.EqualTo(0.5f));
        }
    }
}
