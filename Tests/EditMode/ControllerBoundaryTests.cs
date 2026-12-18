using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Balancy.Tests
{
    public class ControllerBoundaryTests
    {
        private static readonly MethodInfo OnStatusUpdate = typeof(Controller)
            .GetMethod("OnStatusUpdate", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo ClearCallbacks = typeof(Callbacks)
            .GetMethod("ClearAll", BindingFlags.Static | BindingFlags.NonPublic);

        [SetUp]
        public void SetUp()
        {
            Main.Stop();
            ClearCallbacks.Invoke(null, null);
        }

        [TearDown]
        public void TearDown()
        {
            Main.Stop();
            ClearCallbacks.Invoke(null, null);
        }

        [Test]
        public void InitRejectsNullConfigBeforeCrossingNativeBoundary()
        {
            LogAssert.Expect(LogType.Error, "Balancy Init Failed. Config must not be null;");
            Assert.DoesNotThrow(() => Main.Init(null));
            Assert.That(Main.IsReadyToUse, Is.False);
        }

        [Test]
        public void InitRejectsMissingCredentialsBeforeCrossingNativeBoundary()
        {
            LogAssert.Expect(LogType.Error, "Balancy Init Failed. Please provide Api Game Id in Config;");
            Assert.DoesNotThrow(() => Main.Init(new AppConfig { PublicKey = "key" }));

            LogAssert.Expect(LogType.Error, "Balancy Init Failed. Please provide Public Key in Config;");
            Assert.DoesNotThrow(() => Main.Init(new AppConfig { ApiGameId = "game" }));
            Assert.That(Main.IsReadyToUse, Is.False);
        }

        [Test]
        public void NullNativeNotificationCannotEscapeIntoNativeCaller()
        {
            LogAssert.Expect(LogType.Error, new Regex("System\\.NullReferenceException"));
            Assert.DoesNotThrow(() => OnStatusUpdate.Invoke(null, new object[] { IntPtr.Zero }));
        }

        [Test]
        public void ThrowingGameNotificationCallbackCannotEscapeIntoNativeCaller()
        {
            var pointer = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                // Notifications.NotificationType.SignedOut == 20. NotificationBase
                // starts with that enum on native platforms.
                Marshal.WriteInt32(pointer, 20);
                var calls = 0;
                Callbacks.OnSignedOut += () =>
                {
                    calls++;
                    throw new InvalidOperationException("signed-out callback failure");
                };
                LogAssert.Expect(LogType.Error, new Regex("signed-out callback failure"));

                Assert.DoesNotThrow(() => OnStatusUpdate.Invoke(null, new object[] { pointer }));
                Assert.That(calls, Is.EqualTo(1));
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        [Test]
        public void ThrowingSignedOutSubscriberDoesNotSkipLaterSubscribers()
        {
            var calls = 0;
            Callbacks.OnSignedOut += () => throw new InvalidOperationException("first signed-out subscriber failed");
            Callbacks.OnSignedOut += () => calls++;

            LogAssert.Expect(LogType.Error, new Regex("first signed-out subscriber failed"));
            Assert.DoesNotThrow(() => DispatchNotification(20)); // SignedOut
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void ThrowingUserRefreshedSubscriberDoesNotSkipLaterSubscribers()
        {
            var calls = 0;
            Callbacks.OnGameRefreshed += () => throw new InvalidOperationException("first refreshed subscriber failed");
            Callbacks.OnGameRefreshed += () => calls++;

            LogAssert.Expect(LogType.Error, new Regex("first refreshed subscriber failed"));
            Assert.DoesNotThrow(() => DispatchNotification(4)); // UserRefreshed
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void ThrowingDisconnectedSubscriberDoesNotSkipLaterSubscribers()
        {
            var calls = 0;
            Callbacks.OnDisconnected += _ => throw new InvalidOperationException("first disconnected subscriber failed");
            Callbacks.OnDisconnected += reason =>
            {
                Assert.That(reason, Is.EqualTo(Callbacks.DisconnectReason.AnotherSessionConflict));
                calls++;
            };

            LogAssert.Expect(LogType.Error, new Regex("first disconnected subscriber failed"));
            Assert.DoesNotThrow(() => DispatchNotification(6)); // DisconnectAnotherSessionConflict
            Assert.That(calls, Is.EqualTo(1));
        }

        [TestCase(0, "event-实例", 0)]
        [TestCase(1, "offer-实例", 1)]
        [TestCase(2, "group-实例", 0)]
        [TestCase(3, null, 1)]
        [TestCase((int)Callbacks.LiveOpsContentKind.DailyBonus, null, 0)]
        [TestCase((int)Callbacks.LiveOpsContentKind.DailyBonus, null, 1)]
        public void AvailabilityDispatchCopiesUtf8IdentityAndOnlyInvokesItsOwnSubscribers(
            int kind, string instanceId, int change)
        {
            var model = Marshal.StringToCoTaskMemUTF8("模型");
            var instance = Marshal.StringToCoTaskMemUTF8(instanceId);
            Callbacks.LiveOpsAvailabilityChangedInfo? received = null;
            int lifecycleCalls = 0;
            Callbacks.OnNewEventActivated += _ => lifecycleCalls++;
            Callbacks.OnEventRemoved += _ => lifecycleCalls++;
            Callbacks.OnEventDeactivated += _ => lifecycleCalls++;
            Callbacks.OnNewOfferActivated += _ => lifecycleCalls++;
            Callbacks.OnOfferDeactivated += (_, __) => lifecycleCalls++;
            Callbacks.OnNewOfferGroupActivated += _ => lifecycleCalls++;
            Callbacks.OnOfferGroupDeactivated += _ => lifecycleCalls++;
            Callbacks.OnNewAbTestStarted += _ => lifecycleCalls++;
            Callbacks.OnAbTestEnded += _ => lifecycleCalls++;
            Callbacks.OnLiveOpsAvailabilityChanged += _ => throw new InvalidOperationException("availability subscriber failed");
            Callbacks.OnLiveOpsAvailabilityChanged += info => received = info;
            try
            {
                LogAssert.Expect(LogType.Error, new Regex("availability subscriber failed"));
                typeof(Controller).GetMethod("DispatchAvailabilityChanged", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { kind, model, instance, change });
            }
            finally
            {
                Marshal.FreeCoTaskMem(model);
                Marshal.FreeCoTaskMem(instance);
            }
            Assert.That(received.HasValue, Is.True);
            Assert.That((int)received.Value.ContentKind, Is.EqualTo(kind));
            Assert.That(received.Value.ModelId, Is.EqualTo("模型"));
            Assert.That(received.Value.InstanceId, Is.EqualTo(instanceId));
            Assert.That((int)received.Value.Change, Is.EqualTo(change));
            Assert.That(lifecycleCalls, Is.Zero);
            ClearCallbacks.Invoke(null, null);
            Assert.That(Callbacks.OnLiveOpsAvailabilityChanged, Is.Null);
        }

        [TestCase("LiveOpsNotification_OnNewEventActivated")]
        [TestCase("LiveOpsNotification_OnEventDeactivated")]
        [TestCase("LiveOpsNotification_OnEventRemoved")]
        public void LegacyDynamicEventReaderPreservesThePointerForEachEventLayout(string name)
        {
            var flags = BindingFlags.Static | BindingFlags.NonPublic;
            var legacy = typeof(Controller).GetField("_useLegacyEventNotificationLayout", flags);
            var read = typeof(Controller).GetMethod("GetDynamicEventInfo", flags);
            var layout = typeof(Controller).Assembly.GetType("Balancy.Core.Notifications+" + name, true);
            var notification = Activator.CreateInstance(layout);
            var expected = new IntPtr(12345);
            layout.GetField("EventInfo").SetValue(notification, expected);
            var buffer = Marshal.AllocHGlobal(Marshal.SizeOf(layout));
            var previous = legacy.GetValue(null);
            try
            {
                Marshal.StructureToPtr(notification, buffer, false);
                legacy.SetValue(null, true);
                Assert.That(read.Invoke(null, new object[] { buffer }), Is.EqualTo(expected));
            }
            finally
            {
                legacy.SetValue(null, previous);
                Marshal.FreeHGlobal(buffer);
            }
        }

        [TestCase("OnNewEventActivated")]
        [TestCase("OnEventDeactivated")]
        [TestCase("OnEventRemoved")]
        public void ExpiredEventNotificationSkipsAllEventSubscribers(string type)
        {
            int calls = 0;
            Callbacks.OnNewEventActivated += _ => calls++;
            Callbacks.OnEventDeactivated += _ => calls++;
            Callbacks.OnEventRemoved += _ => calls++;
            var dispatch = typeof(Controller).GetMethod("DispatchEventNotification", BindingFlags.Static | BindingFlags.NonPublic);
            var notificationType = Enum.Parse(dispatch.GetParameters()[0].ParameterType, type);
            dispatch.Invoke(null, new object[] { notificationType, IntPtr.Zero });
            Assert.That(calls, Is.Zero);
        }

        [Test]
        public void UnknownNotificationIsReportedWithoutThrowing()
        {
            var pointer = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                Marshal.WriteInt32(pointer, int.MaxValue);
                LogAssert.Expect(LogType.Error, new Regex("Unknown notification type"));
                Assert.DoesNotThrow(() => OnStatusUpdate.Invoke(null, new object[] { pointer }));
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        private static void DispatchNotification(int type)
        {
            var pointer = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                Marshal.WriteInt32(pointer, type);
                OnStatusUpdate.Invoke(null, new object[] { pointer });
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
    }
}
