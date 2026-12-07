using System;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The action key held: rotate and scale snapping each switch from their own setting, whatever grid snapping is set to
    public sealed class ChiselSnappingToggleTests
    {
        SnapSettings            m_SnapSettings;
        ActiveTransformSnapping m_TransformSettings;

        [SetUp]
        public void SetUp()
        {
            m_SnapSettings      = Snapping.SnapSettings;
            m_TransformSettings = Snapping.TransformSettings;
        }

        [TearDown]
        public void TearDown()
        {
            Snapping.SnapSettings      = m_SnapSettings;
            Snapping.TransformSettings = m_TransformSettings;
        }

        static bool WithActionKey(bool held, Func<bool> active)
        {
            var result    = false;
            var modifiers = !held ? EventModifiers.None :
                            Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;
            GUIEventWindow.Run(new Event { type = EventType.MouseDrag, modifiers = modifiers }, () => result = active());
            return result;
        }

        [Test]
        public void RotateSnapping_IsSwitchedByTheActionKey([Values] bool enabled, [Values] bool held, [Values] bool gridSnapping)
        {
            Snapping.SnapSettings      = gridSnapping ? SnapSettings.All : SnapSettings.None;
            Snapping.TransformSettings = enabled ? ActiveTransformSnapping.Rotate : ActiveTransformSnapping.None;

            Assert.That(WithActionKey(held, () => Snapping.RotateSnappingActive), Is.EqualTo(enabled != held));
        }

        [Test]
        public void ScaleSnapping_IsSwitchedByTheActionKey([Values] bool enabled, [Values] bool held, [Values] bool gridSnapping)
        {
            Snapping.SnapSettings      = gridSnapping ? SnapSettings.All : SnapSettings.None;
            Snapping.TransformSettings = enabled ? ActiveTransformSnapping.Scale : ActiveTransformSnapping.None;

            Assert.That(WithActionKey(held, () => Snapping.ScaleSnappingActive), Is.EqualTo(enabled != held));
        }
    }
}
