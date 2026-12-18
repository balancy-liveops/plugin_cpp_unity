using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using Balancy.Data.SmartObjects;
using Balancy.Models;
using Balancy.Models.SmartObjects;
using Balancy.Models.SmartObjects.Analytics;
using UnityEngine;

namespace Balancy
{
    public static partial class API
    {
        private class CallbackWithId<T> where T : Balancy.Core.Responses.ResponseData
        {
            public int Id { get; set; }
            public Balancy.Core.ResponseCallback<T> Callback { get; set; }
            public GCHandle Handle { get; set; }
        }
        
        private struct CallbackResult
        {
            public int CallbackId;
            public Balancy.LibraryMethods.API.ResponseCallback StaticCallback;
        }
        
        private abstract class CallbackWrapperBase
        {
            public abstract void InvokeCallback(IntPtr responseDataPtr);
        }
        
        private class TypedCallbackWrapper<T> : CallbackWrapperBase where T : Balancy.Core.Responses.ResponseData
        {
            private readonly Balancy.Core.ResponseCallback<T> _callback;

            public TypedCallbackWrapper(Balancy.Core.ResponseCallback<T> callback)
            {
                _callback = callback;
            }

            public override void InvokeCallback(IntPtr responseDataPtr)
            {
                try
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    // WebGL/Wasm workaround: Marshal.PtrToStructure crashes with
                    // "function signature mismatch" due to IL2CPP using long (i64) for
                    // PtrToStructure's first parameter while Wasm32 uses i32 pointers.
                    // Manually read fields from the packed struct instead.
                    var responseData = ManualMarshal<T>(responseDataPtr);
#else
                    var responseData = Marshal.PtrToStructure<T>(responseDataPtr);
#endif
                    _callback?.Invoke(responseData);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError("Exception in TypedCallbackWrapper: " + e);
                }
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>
        /// Manual field-by-field marshaling for WebGL/Wasm where Marshal.PtrToStructure
        /// crashes due to function signature mismatch in IL2CPP's Wasm implementation.
        /// Reads Pack=1 sequential layout structs: [byte success][int errorCode][LPStr errorMessage][...derived fields]
        /// </summary>
        private static T ManualMarshal<T>(IntPtr ptr) where T : Balancy.Core.Responses.ResponseData
        {
            int offset = 0;

            // Base ResponseData fields (Pack=1):
            // byte success (1 byte)
            byte success = Marshal.ReadByte(ptr, offset);
            offset += 1;

            // int ErrorCode (4 bytes)
            int errorCode = Marshal.ReadInt32(ptr, offset);
            offset += 4;

            // const char* ErrorMessage (pointer-sized: 4 bytes on Wasm32)
            IntPtr errorMessagePtr = Marshal.ReadIntPtr(ptr, offset);
            string errorMessage = errorMessagePtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(errorMessagePtr) : null;
            offset += IntPtr.Size;

            if (typeof(T) == typeof(Balancy.Core.Responses.AuthResponseData))
            {
                // const char* UserId (pointer-sized)
                IntPtr userIdPtr = Marshal.ReadIntPtr(ptr, offset);
                string userId = userIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(userIdPtr) : null;

                var result = new Balancy.Core.Responses.AuthResponseData();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                result.UserId = userId;
                return result as T;
            }
            else if (typeof(T) == typeof(Balancy.Core.Responses.LinkResponseData))
            {
                IntPtr userIdPtr = Marshal.ReadIntPtr(ptr, offset);
                string userId = userIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(userIdPtr) : null;

                var result = new Balancy.Core.Responses.LinkResponseData();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                result.UserId = userId;
                return result as T;
            }
            else if (typeof(T) == typeof(Balancy.Core.Responses.UserInfoResponseData))
            {
                // const char* UserId (pointer-sized)
                IntPtr userIdPtr = Marshal.ReadIntPtr(ptr, offset);
                string userId = userIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(userIdPtr) : null;
                offset += IntPtr.Size;

                // const char* NetworksJson (pointer-sized)
                IntPtr networksJsonPtr = Marshal.ReadIntPtr(ptr, offset);
                string networksJson = networksJsonPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(networksJsonPtr) : null;

                var result = new Balancy.Core.Responses.UserInfoResponseData();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                result.UserId = userId;
                result.NetworksJson = networksJson;
                return result as T;
            }
            else if (typeof(T) == typeof(Balancy.Core.Responses.PurchaseProductResponseData))
            {
                // const char* ProductId (pointer-sized)
                IntPtr productIdPtr = Marshal.ReadIntPtr(ptr, offset);
                string productId = productIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(productIdPtr) : null;
                offset += IntPtr.Size;

                // int removeFromPending (4 bytes) - private field, use reflection
                int removeFromPending = Marshal.ReadInt32(ptr, offset);

                var result = new Balancy.Core.Responses.PurchaseProductResponseData();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                result.ProductId = productId;
                var field = typeof(Balancy.Core.Responses.PurchaseProductResponseData)
                    .GetField("removeFromPending", BindingFlags.NonPublic | BindingFlags.Instance);
                field?.SetValue(result, removeFromPending);
                return result as T;
            }
            else if (typeof(T) == typeof(Balancy.Core.Responses.CloudDataResponseData))
            {
                // const char* Data (pointer-sized)
                IntPtr dataPtr = Marshal.ReadIntPtr(ptr, offset);
                string data = dataPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(dataPtr) : null;
                offset += IntPtr.Size;

                // int Version (4 bytes)
                int version = Marshal.ReadInt32(ptr, offset);

                var result = new Balancy.Core.Responses.CloudDataResponseData();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                result.Data = data;
                result.Version = version;
                return result as T;
            }
            else
            {
                // Fallback for unknown types - create base ResponseData
                var result = System.Activator.CreateInstance<T>();
                result.Success = success == 1;
                result.ErrorCode = errorCode;
                result.ErrorMessage = errorMessage;
                return result;
            }
        }
#endif
        
        private static readonly Dictionary<int, CallbackWrapperBase> _callbackStorage = new Dictionary<int, CallbackWrapperBase>();
        private static readonly object _callbackLock = new object();
        private static int _callbackIdCounter = 0;

        internal static void CleanUpPendingCallbacks()
        {
            lock (_callbackLock)
            {
                _callbackStorage.Clear();
            }
            CleanUpPendingPurchaseCallbacks();
        }
        
        [AOT.MonoPInvokeCallback(typeof(LibraryMethods.API.ResponseCallback))]
        private static void StaticResponseHandler(int callbackId, IntPtr responseDataPtr)
        {
            CallbackWrapperBase callbackWrapper = null;
            lock (_callbackLock)
            {
                if (_callbackStorage.TryGetValue(callbackId, out callbackWrapper))
                {
                    _callbackStorage.Remove(callbackId);
                }
            }
            
            if (callbackWrapper != null)
            {
                try
                {
                    callbackWrapper.InvokeCallback(responseDataPtr);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError($"Exception in StaticResponseHandler for callback {callbackId}: " + e);
                }
            }
            else
            {
                UnityEngine.Debug.LogError($"Callback with ID {callbackId} not found");
            }
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        private static Core.Responses.Product ConstructProductWebGL(IntPtr dataPtr, int index)
        {
            int elemSize = Marshal.SizeOf<Core.Responses.InteropProductData>();
            int pOff = 0;
            IntPtr itemPtr = IntPtr.Add(dataPtr, index * elemSize);
            IntPtr baseIdPtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            int pType = Marshal.ReadInt32(itemPtr, pOff); pOff += 4;
            IntPtr itemIdPtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            IntPtr namePtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            IntPtr descPtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            IntPtr locNamePtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            IntPtr locDescPtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            IntPtr iconPtr = Marshal.ReadIntPtr(itemPtr, pOff); pOff += IntPtr.Size;
            // float is 4 bytes - read as int bits and convert
            int priceBits = Marshal.ReadInt32(itemPtr, pOff);
            float priceVal = BitConverter.ToSingle(BitConverter.GetBytes(priceBits), 0);

            return new Core.Responses.Product
            {
                base_id = baseIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(baseIdPtr) : null,
                type = (byte)pType,
                item_id = itemIdPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(itemIdPtr) : null,
                name = namePtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(namePtr) : null,
                description = descPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(descPtr) : null,
                localized_name = locNamePtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(locNamePtr) : null,
                localized_description = locDescPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(locDescPtr) : null,
                icon = iconPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(iconPtr) : null,
                price = priceVal
                
            };
        }
#else
        private static Core.Responses.Product ConstructProductWebGL(IntPtr dataPtr, int index)
        {
            int elemSize = Marshal.SizeOf<Core.Responses.InteropProductData>();
            IntPtr itemPtr = IntPtr.Add(dataPtr, index * elemSize);
            var interop = Marshal.PtrToStructure<Core.Responses.InteropProductData>(itemPtr);

            return new Core.Responses.Product
            {
                base_id = Marshal.PtrToStringAnsi(interop.base_id),
                type = (byte)interop.type,
                item_id = Marshal.PtrToStringAnsi(interop.item_id),
                name = Marshal.PtrToStringAnsi(interop.name),
                description = Marshal.PtrToStringAnsi(interop.description),
                localized_name = Marshal.PtrToStringAnsi(interop.localized_name),
                localized_description = Marshal.PtrToStringAnsi(interop.localized_description),
                icon =  Marshal.PtrToStringAnsi(interop.icon),
                price = interop.price,
            };
        }
#endif
        
        private class TypedCallbackProductResponseDataWrapper : CallbackWrapperBase
        {
            private readonly Balancy.Core.ResponseCallback<Core.Responses.ProductResponseData> _callback;

            public TypedCallbackProductResponseDataWrapper(Balancy.Core.ResponseCallback<Core.Responses.ProductResponseData> callback)
            {
                _callback = callback;
            }

            public override void InvokeCallback(IntPtr responseDataPtr)
            {
                try
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    // WebGL/Wasm workaround: manually read fields to avoid Marshal.PtrToStructure crash
                    int offset = 0;
                    byte success = Marshal.ReadByte(responseDataPtr, offset); offset += 1;
                    int errorCode = Marshal.ReadInt32(responseDataPtr, offset); offset += 4;
                    IntPtr errorMsgPtr = Marshal.ReadIntPtr(responseDataPtr, offset); offset += IntPtr.Size;
                    string errorMessage = errorMsgPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(errorMsgPtr) : null;
                    // InteropProductsResponseData derived fields:
                    IntPtr dataPtr = Marshal.ReadIntPtr(responseDataPtr, offset); offset += IntPtr.Size;
#else
                    var response = Marshal.PtrToStructure<Core.Responses.InteropProductResponseData>(responseDataPtr);
                    IntPtr dataPtr = response.data;
                    byte success = (byte)(response.Success ? 1 : 0);
                    int errorCode = response.ErrorCode;
                    string errorMessage = response.ErrorMessage;
#endif
                    Core.Responses.Product product = dataPtr == IntPtr.Zero ? null : ConstructProductWebGL(dataPtr, 0);

                    var res = new Core.Responses.ProductResponseData
                    {
                        Product = product,
                        Success = success == 1,
                        ErrorCode = errorCode,
                        ErrorMessage = errorMessage,
                    };

                    _callback?.Invoke(res);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError("Exception in TypedCallbackProductResponseDataWrapper: " + e);
                }
            }
        }
        
        private class TypedCallbackProductsResponseDataWrapper : CallbackWrapperBase
        {
            private readonly Balancy.Core.ResponseCallback<Core.Responses.ProductsResponseData> _callback;

            public TypedCallbackProductsResponseDataWrapper(Balancy.Core.ResponseCallback<Core.Responses.ProductsResponseData> callback)
            {
                _callback = callback;
            }

            public override void InvokeCallback(IntPtr responseDataPtr)
            {
                try
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    // WebGL/Wasm workaround: manually read fields to avoid Marshal.PtrToStructure crash
                    int offset = 0;
                    byte success = Marshal.ReadByte(responseDataPtr, offset); offset += 1;
                    int errorCode = Marshal.ReadInt32(responseDataPtr, offset); offset += 4;
                    IntPtr errorMsgPtr = Marshal.ReadIntPtr(responseDataPtr, offset); offset += IntPtr.Size;
                    string errorMessage = errorMsgPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(errorMsgPtr) : null;
                    // InteropProductsResponseData derived fields:
                    IntPtr dataPtr = Marshal.ReadIntPtr(responseDataPtr, offset); offset += IntPtr.Size;
                    int count = Marshal.ReadInt32(responseDataPtr, offset);
#else
                    var response = Marshal.PtrToStructure<Core.Responses.InteropProductsResponseData>(responseDataPtr);
                    var count = response.size;
                    IntPtr dataPtr = response.data;
                    byte success = (byte)(response.Success ? 1 : 0);
                    int errorCode = response.ErrorCode;
                    string errorMessage = response.ErrorMessage;
#endif

                    var products = new List<Core.Responses.Product>(count);
#if UNITY_WEBGL && !UNITY_EDITOR
                    for (int i = 0; i < count; i++)
                    {
                        var product = ConstructProductWebGL(dataPtr, i);
                        products.Add(product);
                    }
#else
                    for (int i = 0; i < count; i++)
                    {
                        var product = ConstructProductWebGL(dataPtr, i);

                        products.Add(product);
                    }
#endif
                    var res = new Core.Responses.ProductsResponseData
                    {
                        Products = products,
                        Success = success == 1,
                        ErrorCode = errorCode,
                        ErrorMessage = errorMessage,
                    };

                    _callback?.Invoke(res);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError("Exception in TypedCallbackProductsResponseDataWrapper: " + e);
                }
            }
        }
        
        private static CallbackResult ProtectedFromGCCallback<T>(Balancy.Core.ResponseCallback<T> callback, Func<Balancy.Core.ResponseCallback<T>, CallbackWrapperBase> customWrapperCreator = null)  where T : Balancy.Core.Responses.ResponseData
        {
            int callbackId;
            lock (_callbackLock)
            {
                callbackId = ++_callbackIdCounter;
            }
            
            var wrapper = customWrapperCreator != null ? customWrapperCreator(callback) : new TypedCallbackWrapper<T>(callback);
            
            lock (_callbackLock)
            {
                _callbackStorage[callbackId] = wrapper;
            }
            
            return new CallbackResult
            {
                CallbackId = callbackId,
                StaticCallback = StaticResponseHandler
            };
        }
        private static BalancyStatus _status;
        
        public enum AdType
        {
            None = 0,
            Rewarded,
            Interstitial,
            Custom
        }

        public static BalancyStatus GetStatus()
        {
            var ptr = Balancy.LibraryMethods.General.balancyGetStatus();
            if (_status == null)
                _status = new BalancyStatus();
            _status.SetData(ptr);
            return _status;
        }
        
        [Obsolete("Try not to use it")]
        public static bool SoftPurchaseStoreItem(StoreItem storeItem)
        {
            return Balancy.LibraryMethods.API.balancySoftPurchaseStoreItem(storeItem?.GetRawPointer() ?? IntPtr.Zero);
        }
        
        public static bool SoftPurchaseShopSlot(Balancy.Data.SmartObjects.ShopSlot shopSlot)
        {
            return Balancy.LibraryMethods.API.balancySoftPurchaseShopSlot(shopSlot?.GetRawPointer() ?? IntPtr.Zero);
        }

        public static bool SoftPurchaseGameOffer(OfferInfo offerInfo)
        {
            return Balancy.LibraryMethods.API.balancySoftPurchaseGameOffer(offerInfo?.GetRawPointer() ?? IntPtr.Zero);
        }

        public static bool SoftPurchaseGameOfferGroup(OfferGroupInfo offerGroupInfo, StoreItem storeItem)
        {
            return Balancy.LibraryMethods.API.balancySoftPurchaseGameOfferGroup(offerGroupInfo?.GetRawPointer() ?? IntPtr.Zero, storeItem?.GetRawPointer() ?? IntPtr.Zero);
        }
        
        [Obsolete("Try not to use it")]
        public static void HardPurchaseStoreItem(StoreItem storeItem, Balancy.Core.PaymentInfo paymentInfo,
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.PurchaseProductResponseData> callback, bool requireValidation)
        {
            var callbackResult = ProtectedFromGCCallback(callback);
            Balancy.LibraryMethods.API.balancyHardPurchaseStoreItem(storeItem?.GetRawPointer() ?? IntPtr.Zero, paymentInfo,
                callbackResult.CallbackId, callbackResult.StaticCallback, requireValidation);
        }
        
        public static void HardPurchaseShopSlot(Balancy.Data.SmartObjects.ShopSlot shopSlot, Balancy.Core.PaymentInfo paymentInfo,
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.PurchaseProductResponseData> callback, bool requireValidation)
        {
            var callbackResult = ProtectedFromGCCallback(callback);
            Balancy.LibraryMethods.API.balancyHardPurchaseShopSlot(shopSlot?.GetRawPointer() ?? IntPtr.Zero, paymentInfo,
                callbackResult.CallbackId, callbackResult.StaticCallback, requireValidation);
        }

        public static void GetProduct(string productId, Balancy.Core.ResponseCallback<Balancy.Core.Responses.ProductResponseData> callback)
        {
            var callbackResult = ProtectedFromGCCallback(callback, responseCallback => new TypedCallbackProductResponseDataWrapper(responseCallback));

            LibraryMethods.API.balancyGetProduct(productId, callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void HardPurchaseGameOffer(OfferInfo offerInfo, Balancy.Core.PaymentInfo paymentInfo,
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.PurchaseProductResponseData> callback, bool requireValidation)
        {
            var callbackResult = ProtectedFromGCCallback(callback);
            Balancy.LibraryMethods.API.balancyHardPurchaseGameOffer(offerInfo?.GetRawPointer() ?? IntPtr.Zero, paymentInfo,
                callbackResult.CallbackId, callbackResult.StaticCallback, requireValidation);
        }

        public static void HardPurchaseGameOfferGroup(OfferGroupInfo offerGroupInfo, StoreItem storeItem, Balancy.Core.PaymentInfo paymentInfo,
            Balancy.Core.ResponseCallback<Balancy.Core.Responses.PurchaseProductResponseData> callback, bool requireValidation)
        {
            var callbackResult = ProtectedFromGCCallback(callback);
            Balancy.LibraryMethods.API.balancyHardPurchaseGameOfferGroup(offerGroupInfo?.GetRawPointer() ?? IntPtr.Zero, storeItem?.GetRawPointer() ?? IntPtr.Zero, paymentInfo,
                callbackResult.CallbackId, callbackResult.StaticCallback, requireValidation);
        }

        public static void GetProducts(Balancy.Core.ResponseCallback<Balancy.Core.Responses.ProductsResponseData> callback)
        {
            var callbackResult = ProtectedFromGCCallback(callback, responseCallback => new TypedCallbackProductsResponseDataWrapper(responseCallback));

            LibraryMethods.API.balancyGetProducts(callbackResult.CallbackId, callbackResult.StaticCallback);
        }

        public static void TrackAdRevenue(AdType type, double revenue, string placement) => 
            LibraryMethods.Profile.balancySystemProfileTrackRevenue(type, revenue, placement);
        
        public static bool StartAbTestManually(ABTest abTest, ABTestVariant variant)
        {
            return Balancy.LibraryMethods.General.balancyStartAbTestManually(abTest?.GetRawPointer() ?? IntPtr.Zero, variant?.GetRawPointer() ?? IntPtr.Zero);
        }

        /// <summary>
        /// Custom cloud storage — read and write your own key/value data in arbitrary
        /// collections. Values are arbitrary JSON. All operations go straight to the cloud
        /// (no local cache) and complete asynchronously via the callback.
        /// </summary>
        public static class CloudStorage
        {
            /// <summary>
            /// Writes a single key to a collection. <paramref name="jsonValue"/> must be a valid
            /// JSON value (e.g. "42", "true", "\"hello\"", "{\"a\":1}", "[1,2,3]"). If
            /// <paramref name="version"/> is non-negative it is sent as an extra consistency
            /// check — the write fails if the stored version differs (-1 = no check).
            /// </summary>
            public static void SetValue(string collection, string key, string jsonValue,
                Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback = null, int version = -1)
            {
                var json = new StringBuilder();
                json.Append('{');
                AppendJsonKeyValue(json, key, jsonValue);
                json.Append('}');

                string versionsJson = null;
                if (version >= 0)
                {
                    var v = new StringBuilder();
                    v.Append('{').Append('"');
                    AppendEscaped(v, key);
                    v.Append("\":").Append(version).Append('}');
                    versionsJson = v.ToString();
                }

                Write(collection, json.ToString(), versionsJson, callback);
            }

            /// <summary>
            /// Writes several keys to a collection at once. <paramref name="keyValues"/> maps each
            /// key to its raw JSON value. Optionally pass <paramref name="versions"/> mapping a
            /// subset of keys to an expected version for consistency validation.
            /// </summary>
            public static void SetValues(string collection, IDictionary<string, string> keyValues,
                Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback = null,
                IDictionary<string, int> versions = null)
            {
                var json = new StringBuilder();
                json.Append('{');
                bool first = true;
                if (keyValues != null)
                {
                    foreach (var kvp in keyValues)
                    {
                        if (!first)
                            json.Append(',');
                        AppendJsonKeyValue(json, kvp.Key, kvp.Value);
                        first = false;
                    }
                }
                json.Append('}');

                string versionsJson = null;
                if (versions != null && versions.Count > 0)
                {
                    var v = new StringBuilder();
                    v.Append('{');
                    bool firstV = true;
                    foreach (var kvp in versions)
                    {
                        if (!firstV)
                            v.Append(',');
                        v.Append('"');
                        AppendEscaped(v, kvp.Key);
                        v.Append("\":").Append(kvp.Value);
                        firstV = false;
                    }
                    v.Append('}');
                    versionsJson = v.ToString();
                }

                Write(collection, json.ToString(), versionsJson, callback);
            }

            /// <summary>
            /// Reads a single key from a collection. On success the response's Data holds the
            /// key's JSON value (empty if the key does not exist) and Version holds its stored
            /// version (-1 if absent).
            /// </summary>
            public static void GetValue(string collection, string key,
                Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback)
            {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyCloudStorage_ReadKey(collection, key, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            /// <summary>
            /// Reads a whole collection. On success the response's Data holds a JSON object
            /// mapping every key to its value (Version is -1 for a whole-collection read).
            /// </summary>
            public static void GetCollection(string collection,
                Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback)
            {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyCloudStorage_ReadCollection(collection, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            private static void Write(string collection, string keyValuesJson, string versionsJson,
                Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback)
            {
                var callbackResult = ProtectedFromGCCallback(callback ?? (_ => { }));
                Balancy.LibraryMethods.API.balancyCloudStorage_Write(collection, keyValuesJson, versionsJson, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            private static void AppendJsonKeyValue(StringBuilder json, string key, string jsonValue)
            {
                json.Append('"');
                AppendEscaped(json, key);
                json.Append("\":");
                json.Append(string.IsNullOrEmpty(jsonValue) ? "null" : jsonValue);
            }

            private static void AppendEscaped(StringBuilder json, string s)
            {
                if (string.IsNullOrEmpty(s))
                    return;
                foreach (char c in s)
                {
                    switch (c)
                    {
                        case '"': json.Append("\\\""); break;
                        case '\\': json.Append("\\\\"); break;
                        case '\n': json.Append("\\n"); break;
                        case '\r': json.Append("\\r"); break;
                        case '\t': json.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                                json.Append("\\u").Append(((int)c).ToString("x4"));
                            else
                                json.Append(c);
                            break;
                    }
                }
            }
        }

        public static class Localization
        {
            public static string GetLocalizedValue(string key) {
                return JsonBasedObject.GetStringFromIntPtr(Balancy.LibraryMethods.Localization.balancyLocalization_GetLocalizedValue(key));
            }
            
            public static void ChangeLocalization(string code) {
                Balancy.LibraryMethods.Localization.balancyLocalization_ChangeLocalization(code);
            }
            
            public static string GetCurrentLocalizationCode() {
                return JsonBasedObject.GetStringFromIntPtr(Balancy.LibraryMethods.Localization.balancyLocalization_GetCurrentLocalizationCode());
            }
            
            public static string[] GetAllLocalizationCodes() {
                IntPtr ptr = Balancy.LibraryMethods.Localization.balancyLocalization_GetAllLocalizationCodes(out int size);
                return JsonBasedObject.ReadStringArrayValues(ptr, size);
            }

            public static Balancy.Models.Core.Language GetSystemLanguage() {
                var name = UnityEngine.Application.systemLanguage.ToString();
                foreach (var language in CMS.GetModels<Balancy.Models.Core.Language>(false)) {
                    if (language?.Name == name)
                        return language;
                }
                return null;
            }
        }

        public static class Auth
        {
            public static void AsGuest(Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_AsGuest(callbackResult.CallbackId, callbackResult.StaticCallback);
            }
            
            public static void WithNameAndPassword(string name, string password, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_NameAndPassword(name, password, callbackResult.CallbackId, callbackResult.StaticCallback);
            }
                        
            /// <summary>Sign in with an EroLabs profile, linking the current Balancy session when available.</summary>
            public static void WithErolabs(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Erolabs(userId, token, result.CallbackId, result.StaticCallback);
            }

            public static void WithNutaku(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Nutaku(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            /// <summary>Prepare a short-lived Hooli popup URL for the currently authenticated player.</summary>
            public static void PrepareHoolipay(string origin, bool loginOnly, Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_PrepareHoolipay(origin, loginOnly, result.CallbackId, result.StaticCallback);
            }

            /// <summary>Consume a Hooli ticket and apply the linked or selected Balancy session.</summary>
            public static void WithHoolipayTicket(string ticket, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Hoolipay(ticket, result.CallbackId, result.StaticCallback);
            }

            /// <summary>Embedded Hooli portal: consume the HApps launch token (the SDK signature) and apply the resulting Balancy session. With a
            /// session the current player is linked to the portal identity (or the SDK switches to the player that owns it); without one (AutoLogin=false,
            /// no Auth.* call yet) the server selects that owner or creates a new player, so this works as the first sign-in too.
            /// <paramref name="action"/> is the portal auth action (sign_up, linked, login) and <paramref name="utmJson"/> the UTM fields of the iframe URL; both may be empty.</summary>
            public static void WithHoolipayPortalSignature(string signature, string action, string utmJson, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_HoolipayPortal(signature, action ?? string.Empty, utmJson ?? string.Empty, result.CallbackId, result.StaticCallback);
            }

            /// <summary>Embedded Hooli portal: refresh the verification state of the current player's portal identity. Data holds the raw JSON body.</summary>
            public static void HoolipayPortalProfile(Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyHoolipayPortal_Profile(result.CallbackId, result.StaticCallback);
            }

            /// <summary>Embedded Hooli portal: create a session link for the current player's portal identity. Data holds {url, expiresIn}.</summary>
            public static void HoolipayPortalSessionLink(Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyHoolipayPortal_SessionLink(result.CallbackId, result.StaticCallback);
            }

            /// <summary>Embedded Hooli portal: claim the one-time signup reward flag. Data holds {claimed}.</summary>
            public static void HoolipayPortalClaimReward(Balancy.Core.ResponseCallback<Balancy.Core.Responses.CloudDataResponseData> callback) {
                var result = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyHoolipayPortal_ClaimReward(result.CallbackId, result.StaticCallback);
            }

            public static void WithSteam(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Steam(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithEmailAndPassword(string email, string password, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_EmailAndPassword(email, password, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void GetInfo(Balancy.Core.ResponseCallback<Balancy.Core.Responses.UserInfoResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_GetInfo(callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void UnlinkName(string name, Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_UnlinkName(name, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void UnlinkEmail(string email, Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_UnlinkEmail(email, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void SignOut(Balancy.Core.ResponseCallback<Balancy.Core.Responses.ResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_SignOut(callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithApple(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Apple(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithGoogle(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Google(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithFacebook(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Facebook(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithFirebase(string userId, string token, Balancy.Core.ResponseCallback<Balancy.Core.Responses.AuthResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyAuth_Firebase(userId, token, callbackResult.CallbackId, callbackResult.StaticCallback);
            }
        }

        public static class Link
        {
            public static void WithNameAndPassword(string name, string password, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_NameAndPassword(name, password, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithEmailAndPassword(string email, string password, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_EmailAndPassword(email, password, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithApple(string userId, string token, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_Apple(userId, token, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithGoogle(string userId, string token, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_Google(userId, token, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithFacebook(string userId, string token, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_Facebook(userId, token, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }

            public static void WithFirebase(string userId, string token, bool forceLink, Balancy.Core.ResponseCallback<Balancy.Core.Responses.LinkResponseData> callback) {
                var callbackResult = ProtectedFromGCCallback(callback);
                Balancy.LibraryMethods.API.balancyLink_Firebase(userId, token, forceLink, callbackResult.CallbackId, callbackResult.StaticCallback);
            }
        }

        public static class General
        {
            public static void LevelStarted() {
                Balancy.LibraryMethods.API.balancyGenenal_LevelStarted();
            }
            
            public static void LevelCompleted() {
                Balancy.LibraryMethods.API.balancyGenenal_LevelCompleted();
            }
            
            public static void LevelFailed() {
                Balancy.LibraryMethods.API.balancyGenenal_LevelFailed();
            }
        }
        
        public static class Inventory
        {
            public static int AddItems(Balancy.Models.SmartObjects.Item item, int count) {
                return Balancy.LibraryMethods.General.balancyInventory_AddItems(item?.GetRawPointer() ?? IntPtr.Zero, count);
            }

            public static int RemoveItems(Balancy.Models.SmartObjects.Item item, int count) {
                return Balancy.LibraryMethods.General.balancyInventory_RemoveItems(item?.GetRawPointer() ?? IntPtr.Zero, count);
            }

            public static int GetTotalItemsCount(Balancy.Models.SmartObjects.Item item) {
                return Balancy.LibraryMethods.General.balancyInventory_GetTotalItemsCount(item?.GetRawPointer() ?? IntPtr.Zero);
            }
        }

        public static class Tasks
        {
            public static Balancy.Data.SmartObjects.TaskInfo GetTaskInfo(Balancy.Models.LiveOps.Tasks.BaseTask task)
                => task == null ? null : Profiles.System?.TasksInfo?.FindTaskInfoByTaskUnnyId(task.UnnyId);
            public static bool SetProgress(Balancy.Data.SmartObjects.TaskInfo task, int value)
                => task != null && task.CreateCustomContext().SetProgress(value);
            public static bool AddProgress(Balancy.Data.SmartObjects.TaskInfo task, int amount = 1)
                => task != null && task.CreateCustomContext().AddProgress(amount);
            public static bool CompleteTask(Balancy.Data.SmartObjects.TaskInfo task)
                => task != null && task.CreateCustomContext().Complete();
            public static bool FailTask(Balancy.Data.SmartObjects.TaskInfo task)
                => task != null && task.CreateCustomContext().Fail();

            public static void ActivateTask(Balancy.Models.LiveOps.Tasks.BaseTask task, GameEvent gameEvent = null) {
                Balancy.LibraryMethods.API.balancyTasks_ActivateTask(
                    task?.GetRawPointer() ?? IntPtr.Zero,
                    gameEvent?.GetRawPointer() ?? IntPtr.Zero);
            }

            public static void DeactivateTask(Balancy.Models.LiveOps.Tasks.BaseTask task) {
                Balancy.LibraryMethods.API.balancyTasks_DeactivateTask(task?.GetRawPointer() ?? IntPtr.Zero);
            }

            public static bool ClaimReward(Balancy.Models.LiveOps.Tasks.BaseTask task) {
                return Balancy.LibraryMethods.API.balancyTasks_ClaimReward(task?.GetRawPointer() ?? IntPtr.Zero);
            }

            public static void RestoreFailedTask(Balancy.Models.LiveOps.Tasks.BaseTask task) {
                Balancy.LibraryMethods.API.balancyTasks_RestoreFailedTask(task?.GetRawPointer() ?? IntPtr.Zero);
            }
        }
        
        public static class VisualScripting
        {
            /// <summary>
            /// Run a visual script by its CMS ID.
            /// </summary>
            /// <param name="scriptId">The script's ID in the CMS.</param>
            /// <param name="launcherId">Optional identifier for who launched the script (e.g., a GameEvent UnnyId). Accessible inside the script via GetLauncherId().</param>
            /// <param name="inputJson">Optional JSON string with input parameters keyed by port name. Example: {"GameEvent":"unnyId123","score":100}</param>
            /// <returns>The instance ID of the running script, or empty string on failure.</returns>
            public static string RunScriptById(string scriptId, string launcherId = null, string inputJson = null, Action<string, string> onComplete = null) {
                var instanceId = Marshal.PtrToStringAnsi(
                    Balancy.LibraryMethods.API.balancyScripts_RunById(scriptId, launcherId ?? "", inputJson ?? ""));
                if (onComplete != null && !string.IsNullOrEmpty(instanceId))
                    ScriptCompletionManager.Register(instanceId, onComplete);
                return instanceId;
            }

            /// <summary>
            /// Run a visual script by its name.
            /// </summary>
            /// <param name="scriptName">The script's name in the CMS.</param>
            /// <param name="launcherId">Optional identifier for who launched the script.</param>
            /// <param name="inputJson">Optional JSON string with input parameters keyed by port name.</param>
            /// <param name="onComplete">Optional callback invoked when the script finishes. Receives (exitPortName, outputsJson).</param>
            /// <returns>The instance ID of the running script, or empty string on failure.</returns>
            public static string RunScriptByName(string scriptName, string launcherId = null, string inputJson = null, Action<string, string> onComplete = null) {
                var instanceId = Marshal.PtrToStringAnsi(
                    Balancy.LibraryMethods.API.balancyScripts_RunByName(scriptName, launcherId ?? "", inputJson ?? ""));
                if (onComplete != null && !string.IsNullOrEmpty(instanceId))
                    ScriptCompletionManager.Register(instanceId, onComplete);
                return instanceId;
            }

            /// <summary>
            /// Stop a running visual script by its instance ID.
            /// </summary>
            /// <param name="instanceId">The instance ID returned from RunScriptById/RunScriptByName.</param>
            /// <returns>True if the script was found and stopped.</returns>
            public static bool StopScript(string instanceId) {
                return Balancy.LibraryMethods.API.balancyScripts_Stop(instanceId);
            }

            /// <summary>
            /// Returns "running", "quarantined", "finished", or "not_found".
            /// Quarantined also covers a blocked nested script, because it parks
            /// the parent chain. "finished" is transitional and ordinary polling
            /// usually observes running directly followed by not_found.
            /// </summary>
            public static string GetScriptStatus(string instanceId) {
                return Marshal.PtrToStringAnsi(
                    Balancy.LibraryMethods.API.balancyScripts_GetStatus(instanceId ?? "")) ?? "not_found";
            }

            internal static T CreateTempModelFromScriptOutput<T>(string outputsJson, string outputName) where T : JsonBasedObject, new() {
                var ptr = Balancy.LibraryMethods.Models.balancyCreateTempModelFromJson(
                    outputsJson ?? "",
                    outputName ?? "",
                    JsonBasedObject.GetModelClassName<T>());
                return JsonBasedObject.CreateObject<T>(ptr);
            }
        }

        //This method doesn't work in production
        public static void SetTimeCheatingOffset(int seconds) => LibraryMethods.Extra.balancySetTimeOffset(seconds);
        public static int GetTimeCheatingOffset() => LibraryMethods.Extra.balancyGetTimeOffset();

        private static Func<DateTime> _customUTCTimeProviderFunc;
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        [AOT.MonoPInvokeCallback(typeof(LibraryMethods.Extra.CustomUTCTimeProviderDelegate))]
        private static uint CustomUTCTimeProviderCallback()
        {
            if (_customUTCTimeProviderFunc == null)
                return 0;
            return (uint)(_customUTCTimeProviderFunc().ToUniversalTime() - Epoch).TotalSeconds;
        }

        /// <summary>
        /// Sets a custom UTC time provider that overrides the SDK's internal server time.
        /// The callback should return the current UTC time.
        /// This works in all environments including production.
        /// </summary>
        public static void SetCustomUTCTimeProvider(Func<DateTime> provider)
        {
            if (provider == null)
            {
                ResetCustomUTCTimeProvider();
                return;
            }

            _customUTCTimeProviderFunc = provider;
            LibraryMethods.Extra.balancySetCustomUTCTimeProvider(CustomUTCTimeProviderCallback);
        }

        /// <summary>
        /// Removes the custom UTC time provider and returns to the SDK's internal server time.
        /// </summary>
        public static void ResetCustomUTCTimeProvider()
        {
            _customUTCTimeProviderFunc = null;
            LibraryMethods.Extra.balancyResetCustomUTCTimeProvider();
        }

        public static void NotifyAppPause(int secondsElapsed) => LibraryMethods.Extra.balancyNotifyAppPause(secondsElapsed);
        public static void NotifyAppResume() => LibraryMethods.Extra.balancyNotifyAppResume();
    }
}
