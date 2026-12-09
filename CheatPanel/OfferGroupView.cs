using System;
using Balancy.Data.SmartObjects;
using Balancy.Example;
using Balancy.Models.SmartObjects;
using UnityEngine;

namespace Balancy.Cheats
{
    public class OfferGroupView : OfferBaseView
    {
        [SerializeField] private GameObject storeItemPrefab;
        [SerializeField] private RectTransform content;
        
        private OfferGroupInfo _offerInfo;
        
        public void Init(OfferGroupInfo offerInfo)
        {
            var gameOffer = offerInfo?.GameOfferGroup;
            if (gameOffer == null)
            {
                gameObject.SetActive(false);
                return;
            }

            _offerInfo = offerInfo;
            SetOffer(offerInfo);

            title.text = gameOffer.Name.Value;

            // gameOffer.Icon?.LoadSprite(sprite =>
            // {
            //     Debug.Log("OfferGroupView::set sprite");
            //     imgIcon.sprite = sprite;
            // });

            Refresh();
        }
        
        private void Refresh()
        {
            content.RemoveChildren();
            
            var storeItems = _offerInfo?.GameOfferGroup?.StoreItems;
            if (storeItems == null) return;
            foreach (var storeItem in storeItems)
            {
                if (storeItem == null) continue;
                var newItem = Instantiate(storeItemPrefab, content);
                newItem.SetActive(true);
                newItem.GetComponent<StoreItemView>().Init(storeItem, _offerInfo.CanPurchase(storeItem), TryToBuy);
            }
        }

        private void TryToBuy(StoreItem storeItem)
        {
            Balancy.API.InitPurchaseOffer(_offerInfo, storeItem, (success, error) =>
            {
                Debug.Log("BUY COMPLETE : " + success + " error = " + error);
                if (this != null && isActiveAndEnabled) Refresh();
            });
        }
    }
}