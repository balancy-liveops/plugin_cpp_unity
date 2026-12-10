using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Balancy.Data.SmartObjects;
using Balancy.Models;
using Balancy.Models.SmartObjects;
using UnityEngine;

namespace Balancy
{
    public static partial class API
    {
        private class CallbacksData
        {
            public Actions.BalancyProductInfo ProductInfo;
            public readonly Actions.BalancyProductInfo Checkout;
            public Action<bool, string> Callback;

            public CallbacksData(Actions.BalancyProductInfo productInfo, Action<bool, string> callback)
            {
                ProductInfo = productInfo;
                Checkout = productInfo.CaptureCheckout();
                Callback = callback;
            }
        }

        private static List<CallbacksData> _callbacks = new List<CallbacksData>();
        private static readonly object _purchaseCallbacksLock = new object();

        private static Func<string> _purchaseAccountId = ReadPurchaseAccountId;
#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_ANDROID || UNITY_WSA
        private static bool _purchaseAccountReaderMissing;
#endif
        private static string ReadPurchaseAccountId()
        {
            if (!Controller.IsNativeInitialized) return null;
#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_ANDROID || UNITY_WSA
            if (_purchaseAccountReaderMissing) return null;
            try
            {
                return Marshal.PtrToStringUTF8(LibraryMethods.General.balancyGetPurchaseAccountId());
            }
            catch (EntryPointNotFoundException)
            {
                _purchaseAccountReaderMissing = true;
                return null;
            }
#else
            return Marshal.PtrToStringUTF8(LibraryMethods.General.balancyGetPurchaseAccountId());
#endif
        }

        private static void HardPurchase(Actions.BalancyProductInfo productInfo, Action<bool, string> callback)
        {
            if (productInfo == null)
            {
                InvokePurchaseCallback(callback, false, "Product info is null");
                return;
            }

            productInfo.PurchaseAccountId = _purchaseAccountId();
            productInfo.CheckoutId = Guid.NewGuid().ToString("N");
            var pending = new CallbacksData(productInfo, callback);
            lock (_purchaseCallbacksLock)
                _callbacks.Add(pending);
            try
            {
                Balancy.Actions.Purchasing.GetHardPurchaseCallback()(productInfo);
            }
            catch (Exception exception)
            {
                bool ownsCallback;
                lock (_purchaseCallbacksLock)
                    ownsCallback = _callbacks.Remove(pending);
                Debug.LogException(exception);
                // A synchronous finalization or cleanup may already have claimed
                // this purchase before the provider threw. Only its owner completes it.
                if (ownsCallback)
                    InvokePurchaseCallback(callback, false, exception.Message);
            }
        }

        private static CallbacksData GetCallbackData(Actions.BalancyProductInfo productInfo)
        {
            lock (_purchaseCallbacksLock)
            {
                var exact = _callbacks.Find(entry => ReferenceEquals(entry.ProductInfo, productInfo)
                    || (!string.IsNullOrEmpty(productInfo.CheckoutId) && entry.Checkout.CheckoutId == productInfo.CheckoutId));
                if (exact != null)
                {
                    _callbacks.Remove(exact);
                    return exact;
                }
                if (!string.IsNullOrEmpty(productInfo.CheckoutId)) return null;

                // Older providers may restore only the original fields. A SKU by itself identifies a product,
                // not a checkout. Only a unique matching occurrence or a descriptor bound to an owner can match.
                if (string.IsNullOrEmpty(productInfo.PurchaseAccountId) && string.IsNullOrEmpty(productInfo.OfferInstanceId))
                    return null;
                CallbacksData match = null;
                foreach (var entry in _callbacks)
                {
                    if (!entry.Checkout.SameProduct(productInfo)) continue;
                    if (!string.IsNullOrEmpty(productInfo.PurchaseAccountId) && entry.Checkout.PurchaseAccountId != productInfo.PurchaseAccountId) continue;
                    if (match != null) return null;
                    match = entry;
                }
                if (match != null) _callbacks.Remove(match);
                return match;
            }
        }

        private static void CleanUpPendingPurchaseCallbacks()
        {
            CallbacksData[] pending;
            lock (_purchaseCallbacksLock)
            {
                pending = _callbacks.ToArray();
                _callbacks.Clear();
            }

            foreach (var item in pending)
                InvokePurchaseCallback(item.Callback, false, "SDK stopped");
        }

        private static void InvokePurchaseCallback(Action<bool, string> callback, bool success, string error)
        {
            try { callback?.Invoke(success, error); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        private static void InvokeValidationCallback(Action<bool, bool> callback, bool success, bool removeFromPending)
        {
            try { callback?.Invoke(success, removeFromPending); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        private static void ExecutePurchaseValidation(
            Action<Core.ResponseCallback<Core.Responses.PurchaseProductResponseData>> dispatch,
            Core.ResponseCallback<Core.Responses.PurchaseProductResponseData> callback)
        {
            var completed = 0;
            void Complete(Core.Responses.PurchaseProductResponseData response)
            {
                // A native call may complete synchronously and then throw, or a
                // late response may race a dispatch failure. Only one owns delivery.
                if (System.Threading.Interlocked.Exchange(ref completed, 1) != 0)
                    return;
                callback(response ?? new Core.Responses.PurchaseProductResponseData
                {
                    Success = false,
                    ErrorMessage = "Purchase validation response is null"
                });
            }

            try { dispatch(Complete); }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Complete(new Core.Responses.PurchaseProductResponseData
                {
                    Success = false,
                    ErrorMessage = exception.Message
                });
            }
        }

        public static void NutakuCompletePurchase(int userId, string orderId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CompletePurchaseResponseData> callback)
        {
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.InteropCompletePurchaseResponseData> resCallback = data =>
            {
                var resData = new Balancy.Core.Responses.CompletePurchaseResponseData
                {
                    Success = data.Success,
                    ErrorCode = data.ErrorCode,
                    ErrorMessage = data.ErrorMessage,
                    Data = string.IsNullOrEmpty(data.data)
                        ? null
                        : JsonUtility.FromJson<Balancy.Core.Responses.CompletePurchaseData>(data.data)
                };
                callback?.Invoke(resData);
            };

            var callbackResult = ProtectedFromGCCallback(resCallback);

            LibraryMethods.API.balancyNutakuComplete(userId, orderId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        /// <summary>
        /// Nutaku: list the purchases the server still holds as pending for this user (paid on the Nutaku page, but
        /// never completed by the client, e.g. the app was killed while the browser was open). Data is the server JSON
        /// array [{guid, status, orderId, items}]; the Nutaku module parses it and completes each entry.
        /// </summary>
        public static void NutakuPendingPurchases(Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback)
        {
            var callbackResult = ProtectedFromGCCallback(callback);

            LibraryMethods.API.balancyNutakuPendingPurchases(callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void HoolipayPending(string itemId, int platform, Balancy.Core.ResponseCallback<Balancy.Core.Responses.HoolipayPendingResponseData> callback)
        {
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.InteropCompletePurchaseResponseData> resCallback = data =>
            {
                var resData = new Balancy.Core.Responses.HoolipayPendingResponseData
                {
                    Success = data.Success,
                    ErrorCode = data.ErrorCode,
                    ErrorMessage = data.ErrorMessage,
                    Data = string.IsNullOrEmpty(data.data)
                        ? null
                        : JsonUtility.FromJson<Balancy.Core.Responses.HoolipayPendingData>(data.data)
                };
                callback?.Invoke(resData);
            };

            var callbackResult = ProtectedFromGCCallback(resCallback);

            LibraryMethods.API.balancyHoolipayPending(itemId, platform, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        /// <summary>
        /// Embedded Hooli portal: create a Bridge order for a product. Data is the server JSON {orderId, requestId}
        /// (orderId for HApps MakePayment, requestId for status/claim); the Hoolipay module parses it.
        /// </summary>
        public static void HoolipayPortalPending(string itemId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback)
        {
            var callbackResult = ProtectedFromGCCallback(callback);

            LibraryMethods.API.balancyHoolipayPortalPending(itemId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        /// <summary>
        /// Embedded Hooli portal: read the state of an order. Data is the server JSON
        /// {status: pending|approved|denied, requestId, orderId, ...}; the Hoolipay module parses it.
        /// </summary>
        public static void HoolipayPortalStatus(string requestId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback)
        {
            var callbackResult = ProtectedFromGCCallback(callback);

            LibraryMethods.API.balancyHoolipayPortalStatus(requestId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void HoolipayClaim(string orderId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CompletePurchaseResponseData> callback)
        {
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.InteropCompletePurchaseResponseData> resCallback = data =>
            {
                var resData = new Balancy.Core.Responses.CompletePurchaseResponseData
                {
                    Success = data.Success,
                    ErrorCode = data.ErrorCode,
                    ErrorMessage = data.ErrorMessage,
                    Data = string.IsNullOrEmpty(data.data)
                        ? null
                        : JsonUtility.FromJson<Balancy.Core.Responses.CompletePurchaseData>(data.data)
                };
                callback?.Invoke(resData);
            };

            var callbackResult = ProtectedFromGCCallback(resCallback);

            LibraryMethods.API.balancyHoolipayClaim(orderId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void SteamInitPurchase(string steamId, string itemId, string description, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CompletePurchaseResponseData> callback)
        {
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.InteropCompletePurchaseResponseData> resCallback = data =>
            {
                var resData = new Balancy.Core.Responses.CompletePurchaseResponseData
                {
                    Success = data.Success,
                    ErrorCode = data.ErrorCode,
                    ErrorMessage = data.ErrorMessage,
                    Data = string.IsNullOrEmpty(data.data)
                        ? null
                        : JsonUtility.FromJson<Balancy.Core.Responses.CompletePurchaseData>(data.data)
                };
                callback?.Invoke(resData);
            };

            var callbackResult = ProtectedFromGCCallback(resCallback);

            LibraryMethods.API.balancySteamInit(steamId, itemId, description, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void SteamCompletePurchase(string orderId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CompletePurchaseResponseData> callback)
        {
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.InteropCompletePurchaseResponseData> resCallback = data =>
            {
                var resData = new Balancy.Core.Responses.CompletePurchaseResponseData
                {
                    Success = data.Success,
                    ErrorCode = data.ErrorCode,
                    ErrorMessage = data.ErrorMessage,
                    Data = string.IsNullOrEmpty(data.data)
                        ? null
                        : JsonUtility.FromJson<Balancy.Core.Responses.CompletePurchaseData>(data.data)
                };
                callback?.Invoke(resData);
            };

            var callbackResult = ProtectedFromGCCallback(resCallback);

            LibraryMethods.API.balancySteamComplete(orderId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void FinalizedHardPurchase(Actions.PurchaseResult result,
            Balancy.Actions.BalancyProductInfo productInfo, Core.PaymentInfo paymentInfo,
            Action<bool, bool> validationCallback, bool requireReceiptValidation = true)
        {
            Debug.Log("HardPurchase result: " + result);
            Debug.Log("HardPurchase has receipt: " + !string.IsNullOrEmpty(paymentInfo?.Receipt));

// #if UNITY_EDITOR
//             bool requireValidation = false;
//             // paymentInfo.Receipt = "{\"Payload\":\"{\\\"json\\\":\\\"{\\\\\\\"orderId\\\\\\\":\\\\\\\"" +
//             //                       paymentInfo.OrderId + "\\\\\\\",\\\\\\\"productId\\\\\\\":\\\\\\\"" +
//             //                       paymentInfo.ProductId + "\\\\\\\"}\\\",\\\"signature\\\":\\\"bypass\\\"}\"}";
// #else
//             bool requireValidation = true;
// #endif
            bool requireValidation = requireReceiptValidation;
            if (productInfo != null)
            {
                var callback = GetCallbackData(productInfo);

                if (result == Actions.PurchaseResult.Success)
                {
                    if (paymentInfo == null)
                    {
                        InvokeValidationCallback(validationCallback, false, false);
                        InvokePurchaseCallback(callback?.Callback, false, "Payment info is null");
                        return;
                    }

                    void KeepReceipt(string reason)
                    {
                        InvokeValidationCallback(validationCallback, false, false);
                        InvokePurchaseCallback(callback?.Callback, false, reason);
                    }

                    var original = callback?.Checkout ?? productInfo;
                    var owner = original.PurchaseAccountId;
                    if (string.IsNullOrEmpty(owner) || owner != _purchaseAccountId()
                        || (!string.IsNullOrEmpty(productInfo.PurchaseAccountId) && productInfo.PurchaseAccountId != owner)
                        || !original.SameProduct(productInfo))
                    {
                        KeepReceipt("Purchase owner or checkout could not be verified. Keep the receipt for manual recovery.");
                        return;
                    }
                    productInfo = original;
                    if (!string.IsNullOrEmpty(paymentInfo.ProductId) && paymentInfo.ProductId != productInfo.ProductId)
                    {
                        KeepReceipt("The receipt product differs from the original checkout.");
                        return;
                    }

                    void HandleResponse(Balancy.Core.Responses.PurchaseProductResponseData responseData)
                    {
                        if (owner != _purchaseAccountId())
                        {
                            KeepReceipt("The purchase account changed during validation. Keep the receipt for manual recovery.");
                            return;
                        }
                        Debug.Log(
                            $"Response: {responseData.Success} ErrorCode = {responseData.ErrorCode} Message = {responseData.ErrorMessage} Product = {responseData.ProductId}");

                        InvokeValidationCallback(validationCallback, responseData.Success, responseData.RemoveFromPending);
                        InvokePurchaseCallback(callback?.Callback, responseData.Success, responseData.ErrorMessage);

                        if (responseData.Success && owner == _purchaseAccountId())
                        {
                            paymentInfo.PriceUSD = responseData.PriceUSD;
                            try { productInfo.ReportThePurchase(paymentInfo); }
                            catch (Exception exception) { Debug.LogException(exception); }
                        }
                    }

                    ExecutePurchaseValidation(InvokeCallbacks =>
                    {
                        // Reuse the original purchase path. Substituting a base StoreItem loses offer rewards,
                        // slot multipliers and the ownership of a specific occurrence.
                        var storeItem = productInfo.GetStoreItem();
                        if (storeItem == null || string.IsNullOrEmpty(productInfo.StoreItemUnnyId) || storeItem.UnnyId != productInfo.StoreItemUnnyId)
                        {
                            InvokeCallbacks(new Core.Responses.PurchaseProductResponseData { ErrorMessage = Constants.Errors.StoreItemNull });
                            return;
                        }
                        if (string.IsNullOrEmpty(productInfo.ProductId) || storeItem.Price?.Product?.ProductId != productInfo.ProductId)
                        {
                            InvokeCallbacks(new Core.Responses.PurchaseProductResponseData { ErrorMessage = "The checkout product is no longer available." });
                            return;
                        }
                        JsonBasedObject target;
                        switch (productInfo.Type)
                        {
                            case Actions.BalancyProductInfo.PurchaseType.StoreItem:
                                target = storeItem;
                                break;
                            case Actions.BalancyProductInfo.PurchaseType.ShopSlot:
                                var slot = Profiles.System?.ShopsInfo?.FindShopSlot(productInfo.OfferUnnyId);
                                target = slot?.Slot?.StoreItem?.UnnyId == productInfo.StoreItemUnnyId &&
                                    productInfo.CapturedSlotMultiplier && slot.Multiplier == productInfo.SlotMultiplier ? slot : null;
                                break;
                            case Actions.BalancyProductInfo.PurchaseType.Offer:
                                var offer = Profiles.System?.SmartInfo?.FindOfferInfo(productInfo.OfferInstanceId);
                                target = offer?.GameOffer != null && offer.GameOffer.UnnyId == productInfo.OfferUnnyId ? offer : null;
                                break;
                            case Actions.BalancyProductInfo.PurchaseType.OfferGroup:
                                var group = Profiles.System?.SmartInfo?.FindOfferGroupInfo(productInfo.OfferInstanceId);
                                target = group?.GameOfferGroup != null && group.GameOfferGroup.UnnyId == productInfo.OfferUnnyId ? group : null;
                                break;
                            default:
                                target = null;
                                break;
                        }
                        if (target == null || !target.IsValid)
                        {
                            InvokeCallbacks(new Core.Responses.PurchaseProductResponseData { ErrorMessage = "Original purchase terms are unavailable. Keep the receipt for manual recovery." });
                            return;
                        }
                        var interop = ProtectedFromGCCallback(InvokeCallbacks);
                        try
                        {
                            LibraryMethods.API.balancyHardPurchaseForAccount(owner, (int)productInfo.Type, target.GetRawPointer(),
                                productInfo.Type == Actions.BalancyProductInfo.PurchaseType.OfferGroup ? storeItem.GetRawPointer() : IntPtr.Zero,
                                paymentInfo, interop.CallbackId, interop.StaticCallback, requireValidation);
                        }
                        catch
                        {
                            lock (_callbackLock) _callbackStorage.Remove(interop.CallbackId);
                            throw;
                        }
                    }, HandleResponse);
                }
                else
                {
                    InvokePurchaseCallback(callback?.Callback, false, "");
                }
            }
            else
            {
                Debug.LogError("productInfo is null -> can't validate it");
                if (result == Actions.PurchaseResult.Success) InvokeValidationCallback(validationCallback, false, false);
            }
        }

        private static bool CheckSoftPrice(StoreItem storeItem)
        {
            if (storeItem.HaveEnoughResources())
                return true;

            if (storeItem.Price.Type == PriceType.Ads)
                Balancy.Actions.Ads.GetAdWatchCallback()?.Invoke((success) =>
                {
                    if (success)
                        storeItem.AdWasWatched();
                });

            return false;
        }

        public static void PrepareWebView(Action onReady = null, Action<string> onFailed = null)
        {
            RenderViewsManager.PrepareWebView(onReady, onFailed);
        }

        public static void ShowWebView()
        {
            RenderViewsManager.ShowWebView();
        }

        public static void HideWebView()
        {
            RenderViewsManager.HideWebView();
        }
        
        public static void InitPurchaseShop(Balancy.Data.SmartObjects.ShopSlot shopSlot, Action<bool, string> callback)
        {
            if (shopSlot?.Slot == null)
            {
                callback?.Invoke(false, Constants.Errors.ShopSlotNull);
                return;
            }

            if (shopSlot.Slot.StoreItem == null)
            {
                callback?.Invoke(false, Constants.Errors.StoreItemNull);
                return;
            }

            // Fail before opening a platform purchase or rewarded ad flow. The
            // native core validates the slot again immediately before granting
            // the purchase to protect against stale state and direct callers.
            if (!shopSlot.IsAvailable())
            {
                callback?.Invoke(false, Constants.Errors.ShopSlotNotAvailable);
                return;
            }

            if (shopSlot.Slot.StoreItem.Price.Type == PriceType.Hard &&
                !shopSlot.Slot.StoreItem.Price.IsFree())
            {
                HardPurchase(new Actions.BalancyProductInfo(shopSlot), callback);
            }
            else
            {
                if (!CheckSoftPrice(shopSlot.Slot.StoreItem) || !SoftPurchaseShopSlot(shopSlot))
                {
                    switch (shopSlot.Slot.StoreItem.Price.Type)
                    {
                        case PriceType.Soft:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotEnoughItems);
                            break;
                        case PriceType.Ads:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotAds);
                            break;
                        default:
                            callback?.Invoke(false, Constants.Errors.PurchaseInvalidPriceType);
                            break;
                    }
                } else
                    callback?.Invoke(true, null);
            }
        }

        public static void InitPurchaseOffer(OfferInfo offerInfo, Action<bool, string> callback)
        {
            var gameOffer = offerInfo?.GameOffer;
            if (gameOffer == null)
            {
                callback?.Invoke(false, Constants.Errors.GameOfferNull);
                return;
            }

            var storeItem = gameOffer.StoreItem;
            if (storeItem == null)
            {
                callback?.Invoke(false, Constants.Errors.StoreItemNull);
                return;
            }

            var price = storeItem.Price;
            if (price == null)
            {
                callback?.Invoke(false, Constants.Errors.PurchaseInvalidPriceType);
                return;
            }

            if (price.Type == PriceType.Hard && !price.IsFree())
            {
                HardPurchase(new Actions.BalancyProductInfo(offerInfo), callback);
            }
            else
            {
                if (!CheckSoftPrice(storeItem) || !SoftPurchaseGameOffer(offerInfo))
                {
                    switch (price.Type)
                    {
                        case PriceType.Soft:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotEnoughItems);
                            break;
                        case PriceType.Ads:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotAds);
                            break;
                        default:
                            callback?.Invoke(false, Constants.Errors.PurchaseInvalidPriceType);
                            break;
                    }
                } else
                    callback?.Invoke(true, null);
            }
        }

        public static void InitPurchaseOffer(OfferGroupInfo offerGroupInfo, StoreItem storeItem,
            Action<bool, string> callback)
        {
            if (offerGroupInfo?.GameOfferGroup == null)
            {
                callback?.Invoke(false, Constants.Errors.GameOfferGroupNull);
                return;
            }

            if (storeItem == null)
            {
                callback?.Invoke(false, Constants.Errors.StoreItemNull);
                return;
            }

            if (storeItem.Price.Type == PriceType.Hard && !storeItem.Price.IsFree())
            {
                HardPurchase(new Actions.BalancyProductInfo(offerGroupInfo, storeItem), callback);
            }
            else
            {
                if (!CheckSoftPrice(storeItem) || !SoftPurchaseGameOfferGroup(offerGroupInfo, storeItem))
                {
                    switch (storeItem.Price.Type)
                    {
                        case PriceType.Soft:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotEnoughItems);
                            break;
                        case PriceType.Ads:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotAds);
                            break;
                        default:
                            callback?.Invoke(false, Constants.Errors.PurchaseInvalidPriceType);
                            break;
                    }
                } else
                    callback?.Invoke(true, null);
            }
        }

        [Obsolete("Try not to use it")]
        public static void InitPurchase(StoreItem storeItem, Action<bool, string> callback)
        {
            if (storeItem == null)
            {
                callback?.Invoke(false, Constants.Errors.StoreItemNull);
                return;
            }

            if (storeItem.Price.Type == PriceType.Hard && !storeItem.Price.IsFree())
            {
                HardPurchase(new Actions.BalancyProductInfo(storeItem), callback);
            }
            else
            {
                if (!CheckSoftPrice(storeItem) || !SoftPurchaseStoreItem(storeItem))
                {
                    switch (storeItem.Price.Type)
                    {
                        case PriceType.Soft:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotEnoughItems);
                            break;
                        case PriceType.Ads:
                            callback?.Invoke(false, Constants.Errors.PurchaseNotAds);
                            break;
                        default:
                            callback?.Invoke(false, Constants.Errors.PurchaseInvalidPriceType);
                            break;
                    }
                } else
                    callback?.Invoke(true, null);
            }
        }

        public static void RestorePurchases()
        {
            Balancy.Actions.Purchasing.GetRestorePurchasesCallback()?.Invoke();
        }

        /// <summary>
        /// Per-node visual scripting analytics (vs_node_start / vs_node_finish and
        /// vs_script_start / vs_script_finish).
        ///
        /// Disabled by default: these fire on every executed node — two events per
        /// node — which a script-heavy game produces faster than they can be sent.
        /// Enable it only while debugging script flow.
        /// </summary>
        public static void SetVisualScriptingAnalyticsEnabled(bool enabled)
        {
            LibraryMethods.General.balancySetVisualScriptingAnalyticsEnabled(enabled);
        }

        /// <summary>
        /// Embedded Hooli portal mode. Set it before initialization when the game runs inside the
        /// Hooli portal iframe; analytics events then carry isPortal (API requests are unchanged).
        /// </summary>
        public static void SetPortalMode(bool enabled)
        {
            LibraryMethods.General.balancySetPortalMode(enabled);
        }

        public static bool IsPortalMode()
        {
            return LibraryMethods.General.balancyIsPortalMode();
        }

        /// <summary>
        /// Send a Hooli portal analytics event (signup, signup:portal, portal_linked, reg/login, pay_complete, ...)
        /// through the Balancy analytics pipeline. propertiesJson is a JSON object or empty.
        /// </summary>
        public static void TrackHoolipayPortalEvent(string eventName, string propertiesJson)
        {
            // if (string.IsNullOrEmpty(eventName)) return;
            // LibraryMethods.API.balancyHoolipayPortal_TrackEvent(eventName, propertiesJson ?? string.Empty);
        }

        /// <summary>
        /// Whether per-node visual scripting analytics is currently being collected.
        /// </summary>
        public static bool IsVisualScriptingAnalyticsEnabled()
        {
            return LibraryMethods.General.balancyIsVisualScriptingAnalyticsEnabled();
        }
    }
}
