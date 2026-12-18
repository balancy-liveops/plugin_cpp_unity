using Balancy.Cheats;
using Balancy.Data.SmartObjects;
using Balancy.Example;
using UnityEngine;

namespace Balancy.CheatPanel
{
    public class GameOffersPanel : MonoBehaviour
    {
        [SerializeField] private GameObject offerPrefab;
        [SerializeField] private GameObject offerGroupPrefab;
        [SerializeField] private RectTransform content;
        
        [SerializeField] private GameObject offersHeaderPrefab;
        [SerializeField] private GameObject offerGroupsHeaderPrefab;
        
        private void OnOfferGroupDeactivated(OfferGroupInfo offerGroupInfo)
        {
            Refresh();
        }

        private void OnNewOfferGroupActivated(OfferGroupInfo offerGroupInfo)
        {
            Refresh();
        }

        private void OnOfferDeactivated(OfferInfo offerInfo, bool wasPurchased)
        {
            Refresh();
        }

        private void OnNewOfferActivated(OfferInfo offerInfo)
        {
            Refresh();
        }
        
        private bool _refreshRequested;

        private void OnAvailabilityChanged(Callbacks.LiveOpsAvailabilityChangedInfo info)
        {
            if (info.ContentKind == Callbacks.LiveOpsContentKind.Offer ||
                info.ContentKind == Callbacks.LiveOpsContentKind.OfferGroup)
                _refreshRequested = true;
        }

        private void OnDataUpdated(Callbacks.DataUpdatedStatus status) => _refreshRequested = true;

        private void LateUpdate()
        {
            if (_refreshRequested) Refresh();
        }

        private void OnEnable()
        {
            Balancy.Callbacks.OnLiveOpsAvailabilityChanged += OnAvailabilityChanged;
            Balancy.Callbacks.OnDataUpdated += OnDataUpdated;
            Balancy.Callbacks.OnNewOfferActivated += OnNewOfferActivated;
            Balancy.Callbacks.OnOfferDeactivated += OnOfferDeactivated;
            Balancy.Callbacks.OnNewOfferGroupActivated += OnNewOfferGroupActivated;
            Balancy.Callbacks.OnOfferGroupDeactivated += OnOfferGroupDeactivated;
            
            Refresh();
        }

        private void OnDisable()
        {
            Balancy.Callbacks.OnLiveOpsAvailabilityChanged -= OnAvailabilityChanged;
            Balancy.Callbacks.OnDataUpdated -= OnDataUpdated;
            Balancy.Callbacks.OnNewOfferActivated -= OnNewOfferActivated;
            Balancy.Callbacks.OnOfferDeactivated -= OnOfferDeactivated;
            Balancy.Callbacks.OnNewOfferGroupActivated -= OnNewOfferGroupActivated;
            Balancy.Callbacks.OnOfferGroupDeactivated -= OnOfferGroupDeactivated;
        }

        private void Refresh()
        {
            _refreshRequested = false;
            content.RemoveChildren();
            
            if (!Balancy.Main.IsReadyToUse)
                return;
            
            var smartInfo = Profiles.System?.SmartInfo;
            if (smartInfo == null) return;
            var activeOffers = smartInfo.GameOffers;
            
            if (activeOffers.Count > 0)
            {
                var headerItem = Instantiate(offersHeaderPrefab, content);
                headerItem.SetActive(true);
                
                foreach (var offerInfo in activeOffers)
                {
                    var newItem = Instantiate(offerPrefab, content);
                    newItem.SetActive(true);
                    var offerView = newItem.GetComponent<OfferView>();
                    offerView.Init(offerInfo);
                }
            }
            
            var activeOfferGroups = smartInfo.GameOfferGroups;
            if (activeOfferGroups.Count > 0)
            {
                var headerItem = Instantiate(offerGroupsHeaderPrefab, content);
                headerItem.SetActive(true);
                
                foreach (var offerInfo in activeOfferGroups)
                {
                    var newItem = Instantiate(offerGroupPrefab, content);
                    newItem.SetActive(true);
                    var offerView = newItem.GetComponent<OfferGroupView>();
                    offerView.Init(offerInfo);
                }
            }
        }
    }
}