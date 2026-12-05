using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Chisel.Core.Tests
{
    // Whether Chisel may change an object under version control (ChiselEditability), and the one way edits are recorded
    // (ChiselEditability.TryRecord): a file that can't be checked out locks what is in it, one that isn't checked out yet
    // is checked out by the first edit, and a checkout that fails refuses the edit
    [TestFixture]
    public sealed class ChiselEditabilityTests
    {
        const string kFolder   = "Assets/__ChiselEditabilityTests";
        const string kMaterial = kFolder + "/Locked.mat";
        const string kScene    = kFolder + "/Locked.unity";

        Material material;
        Scene    scene;

        [SetUp]
        public void SetUp()
        {
            TestLocks.Clear();
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            AssetDatabase.CreateAsset(material, kMaterial);
        }

        [TearDown]
        public void TearDown()
        {
            TestLocks.Clear();
            if (scene.IsValid())
                EditorSceneManager.CloseScene(scene, true);
            scene = default;
            AssetDatabase.DeleteAsset(kFolder);
        }

        // A GameObject in the scene kScene, opened next to whatever is open (Unity makes no new scene next to an
        // untitled one that isn't saved, so the scene is written as a file)
        GameObject InSavedScene()
        {
            System.IO.File.WriteAllText(kScene, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            AssetDatabase.ImportAsset(kScene);
            scene = EditorSceneManager.OpenScene(kScene, OpenSceneMode.Additive);
            var gameObject = new GameObject("In a saved scene");
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            return gameObject;
        }

        [Test]
        public void AnAssetThatCantBeCheckedOut_IsLocked_AndSaysWhy()
        {
            TestLocks.Lock(kMaterial, "locked by Pat");

            Assert.That(ChiselEditability.IsLocked(material), Is.True);
            Assert.That(ChiselEditability.LockReason(material), Does.Contain("locked by Pat").And.Contain("Locked.mat"));
        }

        [Test]
        public void AnAssetThatIsntCheckedOut_IsNotLocked()
        {
            TestLocks.NotCheckedOut(kMaterial);

            Assert.That(ChiselEditability.IsLocked(material), Is.False);
            Assert.That(ChiselEditability.LockReason(material), Is.Null);
        }

        [Test]
        public void AnAssetThatIsntCheckedOut_IsCheckedOut_ByTheEdit_ThatIsRecorded()
        {
            TestLocks.NotCheckedOut(kMaterial);

            Assert.That(ChiselEditability.TryRecord(material, "Change"), Is.True);
            material.renderQueue = 2100;

            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { kMaterial }));
            Undo.PerformUndo();
            Assert.That(material.renderQueue, Is.Not.EqualTo(2100), "the edit was recorded");
        }

        [Test]
        public void ALockedAsset_RefusesTheEdit_AndRecordsNothing()
        {
            TestLocks.Lock(kMaterial);
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();

            Assert.That(ChiselEditability.TryRecord(material, "Change"), Is.False);

            Assert.That(TestLocks.CheckedOut, Is.Empty);
            Assert.That(Undo.GetCurrentGroupName(), Is.Not.EqualTo("Change"));
            Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(group));
        }

        [Test]
        public void ACheckoutThatFails_RefusesTheEdit_AndLocksTheAsset_UntilItIsTriedAgain()
        {
            TestLocks.CheckoutFails(kMaterial);
            Assert.That(ChiselEditability.IsLocked(material), Is.False, "nothing says so before the checkout");

            Assert.That(ChiselEditability.TryRecord(material, "Change"), Is.False);

            Assert.That(ChiselEditability.IsLocked(material), Is.True, "after the checkout failed");
            Assert.That(ChiselEditability.LockReason(material), Does.Contain("Locked.mat"));

            ChiselEditability.ForgetFailedCheckouts();
            Assert.That(ChiselEditability.IsLocked(material), Is.False, "tried again");
        }

        [Test]
        public void SeveralObjects_OneOfThemLocked_RecordNone()
        {
            var gameObject = InSavedScene();
            TestLocks.NotCheckedOut(kScene);
            TestLocks.Lock(kMaterial);

            Assert.That(ChiselEditability.TryRecord(new Object[] { gameObject, material }, "Change"), Is.False);

            Assert.That(TestLocks.CheckedOut, Is.Empty, "nothing is checked out for an edit that can't happen");
        }

        [Test]
        public void AnObjectInAScene_IsLocked_WhenItsSceneIs()
        {
            var gameObject = InSavedScene();
            var component  = gameObject.AddComponent<BoxCollider>();
            TestLocks.Lock(kScene);

            Assert.That(ChiselEditability.IsLocked(gameObject), Is.True);
            Assert.That(ChiselEditability.IsLocked(component),  Is.True);
            Assert.That(ChiselEditability.LockReason(component), Does.Contain("Locked.unity"));
        }

        [Test]
        public void AnObjectInASceneThatIsntCheckedOut_ChecksOutTheScene_WhenEdited()
        {
            var gameObject = InSavedScene();
            TestLocks.NotCheckedOut(kScene);

            Assert.That(ChiselEditability.TryRecord(gameObject.transform, "Move"), Is.True);

            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { kScene }));
        }

        [Test]
        public void AnObjectInAnUnsavedScene_IsNotLocked()
        {
            var gameObject = new GameObject("Unsaved");
            try
            {
                Assert.That(ChiselEditability.IsLocked(gameObject), Is.False);
                Assert.That(ChiselEditability.TryRecord(gameObject, "Change"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void AnObjectUnityMarksNotEditable_IsLocked()
        {
            var gameObject = new GameObject("Not editable") { hideFlags = HideFlags.NotEditable };
            var component  = gameObject.AddComponent<BoxCollider>();
            try
            {
                Assert.That(ChiselEditability.IsLocked(gameObject), Is.True);
                Assert.That(ChiselEditability.IsLocked(component),  Is.True, "its components too");
                Assert.That(ChiselEditability.TryRecord(component, "Change"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void AnAssetInAReadOnlyPackage_IsLocked()
        {
            var asset = AssetDatabase.LoadMainAssetAtPath("Packages/com.unity.burst/package.json");
            Assume.That(asset, Is.Not.Null, "the Burst package is installed");

            Assert.That(ChiselEditability.IsLocked(asset), Is.True);
            Assert.That(ChiselEditability.LockReason(asset), Does.Contain("package"));
        }

        [Test]
        public void AChangeThroughASerializedObject_IsApplied_AfterCheckingOut()
        {
            TestLocks.NotCheckedOut(kMaterial);
            var serializedObject = new SerializedObject(material);
            serializedObject.FindProperty("m_CustomRenderQueue").intValue = 2100;

            Assert.That(ChiselEditability.TryApply(serializedObject), Is.True);

            Assert.That(material.renderQueue, Is.EqualTo(2100));
            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { kMaterial }));
        }

        [Test]
        public void AChangeThroughASerializedObject_OfALockedAsset_IsThrownAway()
        {
            TestLocks.Lock(kMaterial);
            var before = material.renderQueue;
            var serializedObject = new SerializedObject(material);
            serializedObject.FindProperty("m_CustomRenderQueue").intValue = 2100;

            Assert.That(ChiselEditability.TryApply(serializedObject), Is.False);

            Assert.That(material.renderQueue, Is.EqualTo(before));
            Assert.That(serializedObject.hasModifiedProperties, Is.False, "nothing is left to apply later");
        }

        [Test]
        public void NothingAndDestroyedObjects_AreNotLocked_ButCantBeRecorded()
        {
            var gameObject = new GameObject("Destroyed");
            Object.DestroyImmediate(gameObject);

            Assert.That(ChiselEditability.IsLocked(null), Is.False);
            Assert.That(ChiselEditability.TryRecord((Object)null, "Change"), Is.False);
            Assert.That(ChiselEditability.TryRecord(gameObject, "Change"), Is.False);
        }
    }
}
