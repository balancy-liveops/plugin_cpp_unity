using System;
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Balancy.Dictionaries;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Balancy.Tests
{
    public class DataObjectsLifecycleTests
    {
        private static readonly Type ManagerType = typeof(DataObjectsManager);
        private static readonly Type PathType = ManagerType.GetNestedType("OneObjectPath", BindingFlags.NonPublic);
        private static readonly Type ViewType = ManagerType.GetNestedType("OneObjectView", BindingFlags.NonPublic);
        private static readonly MethodInfo AddPathCallback = PathType.GetMethod("AddCallback");
        private static readonly MethodInfo ProcessLoadedObject = PathType.GetMethod("ProcessLoadedObject");
        private static readonly MethodInfo AddViewCallback = ViewType.GetMethod("AddCallback");
        private static readonly MethodInfo SetViewPath = ViewType.GetMethod("SetPath");
        private static readonly IDictionary AllObjects = (IDictionary)ManagerType
            .GetField("AllObjects", BindingFlags.Static | BindingFlags.NonPublic)
            .GetValue(null);
        private static readonly IDictionary AllViews = (IDictionary)ManagerType
            .GetField("AllViews", BindingFlags.Static | BindingFlags.NonPublic)
            .GetValue(null);
        private static readonly MethodInfo CleanUp = ManagerType
            .GetMethod("CleanUp", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo ObjectStatus = PathType.BaseType.GetField("Status");
        private static readonly FieldInfo ObjectFilePath = PathType.GetField("FilePath");

        [SetUp]
        public void SetUp() => CleanUp.Invoke(null, null);

        [TearDown]
        public void TearDown() => CleanUp.Invoke(null, null);

        [Test]
        public void ThrowingFileCallbackDoesNotSkipLaterCallbackOrEscape()
        {
            var pathObject = Activator.CreateInstance(PathType, true);
            var first = AsyncLoadHandler.CreateHandler();
            var second = AsyncLoadHandler.CreateHandler();
            var laterCalls = 0;
            AddPathCallback.Invoke(pathObject, new object[]
            {
                first,
                new Action<string>(_ => throw new InvalidOperationException("file callback failed"))
            });
            AddPathCallback.Invoke(pathObject, new object[]
            {
                second,
                new Action<string>(_ => laterCalls++)
            });
            LogAssert.Expect(LogType.Exception, new Regex("file callback failed"));

            Assert.DoesNotThrow(() => ProcessLoadedObject.Invoke(pathObject, new object[] { null }));
            Assert.That(first.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
            Assert.That(second.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
            Assert.That(laterCalls, Is.EqualTo(1));
        }

        [Test]
        public void ThrowingViewCallbackDoesNotSkipLaterCallbackOrEscape()
        {
            var view = Activator.CreateInstance(ViewType, true);
            var first = AsyncLoadHandler.CreateHandler();
            var second = AsyncLoadHandler.CreateHandler();
            var laterCalls = 0;
            AddViewCallback.Invoke(view, new object[]
            {
                first,
                new Action<string>(_ => throw new InvalidOperationException("view callback failed"))
            });
            AddViewCallback.Invoke(view, new object[]
            {
                second,
                new Action<string>(_ => laterCalls++)
            });
            LogAssert.Expect(LogType.Exception, new Regex("view callback failed"));

            Assert.DoesNotThrow(() => SetViewPath.Invoke(view, new object[] { "cached/view.html" }));
            Assert.That(first.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
            Assert.That(second.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
            Assert.That(laterCalls, Is.EqualTo(1));
        }

        [Test]
        public void CleanupCancelsEveryInFlightObjectAndViewHandler()
        {
            var pathObject = Activator.CreateInstance(PathType, true);
            var view = Activator.CreateInstance(ViewType, true);
            var pathHandler = AsyncLoadHandler.CreateHandler();
            var viewHandler = AsyncLoadHandler.CreateHandler();
            AddPathCallback.Invoke(pathObject, new object[] { pathHandler, new Action<string>(_ => { }) });
            AddViewCallback.Invoke(view, new object[] { viewHandler, new Action<string>(_ => { }) });
            AllObjects.Add("object", pathObject);
            AllViews.Add("view", view);

            CleanUp.Invoke(null, null);

            Assert.That(pathHandler.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Cancelled));
            Assert.That(viewHandler.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Cancelled));
            Assert.That(AllObjects.Count, Is.Zero);
            Assert.That(AllViews.Count, Is.Zero);
        }

        [Test]
        public void CancelledHandlerIsNotRevivedByLateCompletion()
        {
            var pathObject = Activator.CreateInstance(PathType, true);
            var handler = AsyncLoadHandler.CreateHandler();
            var calls = 0;
            AddPathCallback.Invoke(pathObject, new object[] { handler, new Action<string>(_ => calls++) });
            handler.Cancel();

            ProcessLoadedObject.Invoke(pathObject, new object[] { null });

            Assert.That(handler.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Cancelled));
            Assert.That(calls, Is.Zero);
        }

        [Test]
        public void CachedFileCallbackFailureCannotEscape()
        {
            var pathObject = Activator.CreateInstance(PathType, true);
            ObjectFilePath.SetValue(pathObject, "cached/file.json");
            ObjectStatus.SetValue(pathObject, Enum.ToObject(ObjectStatus.FieldType, 2));
            AllObjects.Add("cached", pathObject);
            LogAssert.Expect(LogType.Exception, new Regex("cached callback failed"));

            AsyncLoadHandler handler = null;
            Assert.DoesNotThrow(() => handler = DataObjectsManager.GetObject("cached",
                _ => throw new InvalidOperationException("cached callback failed")));
            Assert.That(handler.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PublishedCatalogRechecksRequestedObjectsAndCoalescesWaiters(bool sprite)
        {
            const string id = "publication-test";
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var requests = (IDictionary)ManagerType.GetField("NativeRequests", flags).GetValue(null);
            var complete = ManagerType.GetMethod("CompleteNativeRequest", flags);
            var publish = ManagerType.GetMethod("CatalogPublished", flags);
            var cache = ManagerType.GetField("CACHE_PATH", flags);
            var previousCache = cache.GetValue(null);
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
            System.IO.Directory.CreateDirectory(folder);
            var pixels = new Texture2D(2, 2);
            var outputs = new System.Collections.Generic.List<object>();
            var sprites = new System.Collections.Generic.HashSet<Sprite>();
            var entry = Activator.CreateInstance(sprite ? ManagerType.GetNestedType("OneObjectSprite", BindingFlags.NonPublic) : PathType, true);
            AllObjects.Add(id, entry);
            void Lookup()
            {
                if (sprite)
                    DataObjectsManager.GetSprite(id, value => { outputs.Add(value); if (value != null) sprites.Add(value); });
                else
                    DataObjectsManager.GetObject(id, value => outputs.Add(value));
            }
            void Reply(string file, int ppu)
            {
                var json = file == null ? null : "{\"LocationPath\":\"" + file + "\",\"PixelsPerUnit\":" + ppu + "}";
                complete.Invoke(null, new object[] { id, json });
            }
            try
            {
                cache.SetValue(null, folder + System.IO.Path.DirectorySeparatorChar);
                var png = pixels.EncodeToPNG();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "v1.png"), png);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "v2.png"), png);
                // Supply native metadata completions explicitly. The public lookups still share the normal cache.
                requests[id] = entry;
                Lookup(); Reply("v1.png", 70);
                var original = outputs[0];
                publish.Invoke(null, null);
                requests[id] = entry;
                Lookup(); Lookup();
                Assert.That(outputs.Count, Is.EqualTo(1));
                Reply("v2.png", 110);
                Assert.That(outputs.Count, Is.EqualTo(3));
                Assert.That(outputs[1], Is.EqualTo(outputs[2]));
                if (sprite)
                {
                    Assert.That(((Sprite)original).pixelsPerUnit, Is.EqualTo(70));
                    Assert.That(((Sprite)outputs[1]).pixelsPerUnit, Is.EqualTo(110));
                }
                else StringAssert.EndsWith("v2.png", (string)outputs[1]);
                publish.Invoke(null, null);
                requests[id] = entry;
                Lookup(); Reply("v2.png", 110);
                Assert.That(outputs[3], Is.EqualTo(outputs[1]));
                if (sprite)
                {
                    publish.Invoke(null, null);
                    requests[id] = entry;
                    Lookup(); Reply("v2.png", 135);
                    Assert.That(((Sprite)outputs[4]).pixelsPerUnit, Is.EqualTo(135));
                }
                publish.Invoke(null, null);
                requests[id] = entry;
                Lookup(); Reply(null, 0);
                Assert.That(outputs[outputs.Count - 1], Is.Null);
                requests[id] = entry;
                Lookup(); Reply("v2.png", 135);
                Assert.That(outputs[outputs.Count - 1], Is.Not.Null);
            }
            finally
            {
                AllObjects.Remove(id);
                requests.Remove(id);
                foreach (var value in sprites)
                {
                    var texture = value.texture;
                    UnityEngine.Object.DestroyImmediate(value);
                    UnityEngine.Object.DestroyImmediate(texture);
                }
                UnityEngine.Object.DestroyImmediate(pixels);
                cache.SetValue(null, previousCache);
                System.IO.Directory.Delete(folder, true);
            }
        }

        [TestCase(null)]
        [TestCase("")]
        public void EmptyDataObjectIdCompletesWithoutCrossingNativeBoundary(string id)
        {
            LogAssert.Expect(LogType.Error, new Regex("empty data-object ID"));
            string result = "not-called";

            var handler = DataObjectsManager.GetObject(id, value => result = value);

            Assert.That(handler.GetStatus(), Is.EqualTo(AsyncLoadHandler.Status.Finished));
            Assert.That(result, Is.Null);
        }

        [Test]
        public void WaitForPreloadingBeforeInitializationStillCompletes()
        {
            var calls = 0;
            LogAssert.Expect(LogType.Error, new Regex("SDK is not initialized"));

            Assert.DoesNotThrow(() => DataObjectsManager.WaitForPreloading(() => calls++));

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void CleanupCompletesPendingPreloadWaitersAndIsolatesFailures()
        {
            var pending = (IList)ManagerType
                .GetField("_pendingPreloadCallbacks", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            var laterCalls = 0;
            pending.Add(new Action(() => throw new InvalidOperationException("preload waiter failed")));
            pending.Add(new Action(() => laterCalls++));
            LogAssert.Expect(LogType.Exception, new Regex("preload waiter failed"));

            Assert.DoesNotThrow(() => CleanUp.Invoke(null, null));

            Assert.That(laterCalls, Is.EqualTo(1));
            Assert.That(pending.Count, Is.Zero);
        }
    }
}
