using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // While a rect selection is dragged with nothing tracked yet, its found objects are null: a modifier key pressed
    // then (shift, to add to the selection) has them filtered for generated meshes all the same
    [TestFixture]
    public class ChiselRectSelectionManagerTests
    {
        [Test]
        public void NoObjectsFound_FilteringThemChangesNothing()
        {
            Object[] found = null;
            Assert.That(ChiselRectSelectionManager.RemoveGeneratedMeshesFromArray(ref found), Is.False, "nothing was removed");
            Assert.That(found, Is.Null, "still nothing found");
        }

        [Test]
        public void ObjectsFound_ThoseNotGeneratedAreKept()
        {
            var go = new GameObject("__ChiselRectSelectionManagerTests");
            try
            {
                var found = new Object[] { go };
                Assert.That(ChiselRectSelectionManager.RemoveGeneratedMeshesFromArray(ref found), Is.False, "nothing was removed");
                Assert.That(found, Is.EqualTo(new Object[] { go }), "the object is kept");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
