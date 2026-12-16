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
        public void KeptUpToDateData_OfALockedAsset_IsThrownAway_AndOfAnotherIsAppliedWithoutACheckout()
        {
            TestLocks.NotCheckedOut(kMaterial);
            var serializedObject = new SerializedObject(material);
            serializedObject.FindProperty("m_CustomRenderQueue").intValue = 2100;
            Assert.That(ChiselEditability.ApplyUnlessLocked(serializedObject), Is.True);
            Assert.That(material.renderQueue, Is.EqualTo(2100));
            Assert.That(TestLocks.CheckedOut, Is.Empty, "checked out when it is saved");

            TestLocks.Lock(kMaterial);
            serializedObject.FindProperty("m_CustomRenderQueue").intValue = 2200;
            Assert.That(ChiselEditability.ApplyUnlessLocked(serializedObject), Is.False);
            Assert.That(material.renderQueue, Is.EqualTo(2100));
            Assert.That(serializedObject.hasModifiedProperties, Is.False, "nothing is left to apply later");
        }

        [Test]
        public void NothingIsAdded_UnderAnObjectInALockedScene_AndItSaysWhy()
        {
            var parent = InSavedScene();
            TestLocks.Lock(kScene, "locked by Pat");

            Assert.That(ChiselEditability.TryCreateGameObject("Added", parent.transform, "Add"), Is.Null);
            Assert.That(ChiselEditability.TryAddComponent(parent, typeof(BoxCollider)), Is.Null);
            Assert.That(ChiselEditability.TryInstantiate(parent, parent.transform, "Copy"), Is.Null);

            Assert.That(parent.transform.childCount, Is.Zero);
            Assert.That(parent.GetComponent<BoxCollider>(), Is.Null);
            Assert.That(ChiselEditability.AddLockReason(parent.transform), Does.Contain("locked by Pat"));
        }

        [Test]
        public void WithoutAParent_ObjectsGoIntoTheActiveScene_AndAreNotAddedWhenItIsLocked()
        {
            InSavedScene();
            var active = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            try
            {
                TestLocks.Lock(kScene);
                var before = scene.rootCount;

                Assert.That(ChiselEditability.FileToAddTo(null), Is.EqualTo(kScene));
                Assert.That(ChiselEditability.TryCreateGameObject("Added", null, "Add"), Is.Null);
                Assert.That(scene.rootCount, Is.EqualTo(before));
            }
            finally
            {
                SceneManager.SetActiveScene(active);
            }
        }

        [Test]
        public void AddingToASceneThatIsntCheckedOut_ChecksItOut_AndRecordsTheNewObject()
        {
            var parent = InSavedScene();
            TestLocks.NotCheckedOut(kScene);

            var added = ChiselEditability.TryCreateGameObject("Added", parent.transform, "Add");

            Assert.That(added, Is.Not.Null);
            Assert.That(added.transform.parent, Is.EqualTo(parent.transform));
            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { kScene }));
            Undo.PerformUndo();
            Assert.That(added == null, Is.True, "the creation was recorded");
        }

        [Test]
        public void WhatChiselNeedsToShowAScene_IsMadeEvenWhenItIsLocked()
        {
            var parent = InSavedScene();
            TestLocks.Lock(kScene);

            var made = ChiselEditability.CreateGameObjectEvenIfLocked("Needed", parent.transform, "Make");
            var component = ChiselEditability.AddComponentEvenIfLocked(made, typeof(BoxCollider));

            Assert.That(made, Is.Not.Null);
            Assert.That(component, Is.Not.Null);
        }

        [Test]
        public void ObjectsInALockedScene_AreNotDestroyedOrMoved()
        {
            var inLockedScene = InSavedScene();
            var unsaved = new GameObject("Unsaved");
            try
            {
                TestLocks.Lock(kScene);

                Assert.That(ChiselEditability.TryDestroy(inLockedScene), Is.False);
                Assert.That(inLockedScene != null, Is.True);
                Assert.That(ChiselEditability.TrySetParent(unsaved.transform, inLockedScene.transform, "Move"), Is.False,
                            "not into a locked scene either");
                Assert.That(unsaved.transform.parent, Is.Null);
                Assert.That(ChiselEditability.TrySetSiblingIndex(inLockedScene.transform, 0, "Reorder"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(unsaved);
            }
        }

        [Test]
        public void ObjectsThatAreNotLocked_AreDestroyedAndMoved_RecordedForUndo()
        {
            var parent = InSavedScene();
            var child  = new GameObject("Child");
            SceneManager.MoveGameObjectToScene(child, scene);
            var gone   = new GameObject("Gone");
            SceneManager.MoveGameObjectToScene(gone, scene);

            Assert.That(ChiselEditability.TrySetParent(child.transform, parent.transform, "Move"), Is.True);
            Assert.That(child.transform.parent, Is.EqualTo(parent.transform));
            Assert.That(ChiselEditability.TrySetSiblingIndex(gone.transform, 0, "Reorder"), Is.True);
            Assert.That(gone.transform.GetSiblingIndex(), Is.EqualTo(0));
            Undo.IncrementCurrentGroup();
            Assert.That(ChiselEditability.TryDestroy(gone), Is.True);
            Assert.That(gone == null, Is.True);
            Undo.PerformUndo();
            Assert.That(scene.GetRootGameObjects(), Has.Some.Property("name").EqualTo("Gone"), "the destroy was recorded");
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

        [Test]
        public void FilesChangedWithoutAnObject_AreCheckedOut_UnlessOneOfThemIsLocked()
        {
            var meta = kMaterial + ".meta";
            TestLocks.NotCheckedOut(kMaterial);
            TestLocks.Lock(meta, "locked by Pat");

            Assert.That(ChiselEditability.TryMakeFilesEditable(kMaterial, meta), Is.False);
            Assert.That(TestLocks.CheckedOut, Is.Empty, "nothing is checked out when one of them is locked");
            Assert.That(ChiselEditability.FileLockReason(meta), Does.Contain("locked by Pat").And.Contain("Locked.mat.meta"));
            Assert.That(ChiselEditability.FileLockReason(kMaterial), Is.Null);

            Assert.That(ChiselEditability.TryMakeFilesEditable(kMaterial), Is.True);
            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { kMaterial }));
        }

        [Test]
        public void TheProjectSettings_AreLockedWhenTheirFileIs_AndHideNoFolderThen()
        {
            var settings = ChiselProjectSettings.instance;
            var folder   = kFolder + "/Hidden";
            Assume.That(ChiselProjectSettings.IsHidden(folder), Is.False);
            Assert.That(ChiselEditability.FileOf(settings), Is.EqualTo(ChiselProjectSettings.kSettingsFilePath));

            TestLocks.Lock(ChiselProjectSettings.kSettingsFilePath, "locked by Pat");

            Assert.That(ChiselEditability.LockReason(settings), Does.Contain("locked by Pat"));
            Assert.That(ChiselProjectSettings.HideFolder(folder), Is.False);
            Assert.That(ChiselProjectSettings.IsHidden(folder), Is.False);
        }

        [Test]
        public void AnAsset_IsNotPreloaded_WhenPlayerSettingsAreLocked()
        {
            Assume.That(ChiselPreloadedAssets.Contains(material), Is.False);
            TestLocks.Lock(ChiselPreloadedAssets.kPlayerSettingsFile);

            Assert.That(ChiselPreloadedAssets.TryAdd(material), Is.False);
            Assert.That(ChiselPreloadedAssets.Contains(material), Is.False);
        }
    }
}
