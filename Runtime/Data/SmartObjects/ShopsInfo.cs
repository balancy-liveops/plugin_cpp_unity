
using System;

namespace Balancy.Data.SmartObjects
{
    public class ShopsInfo : Balancy.Data.BaseData 
    {
        private string _unnyIdActiveShop;
        
		private SmartList<Balancy.Data.SmartObjects.GameShop> _gameShops;
        public SmartList<Balancy.Data.SmartObjects.GameShop> GameShops => _gameShops;

        public GameShop ActiveShopInfo
        {
            get
            {
                for (int i = 0; i < _gameShops.Count; i++)
                {
                    var shop = _gameShops[i];
                    if (shop?.ShopUnnyId == _unnyIdActiveShop && shop?.Shop != null)
                        return shop;
                }

                return null;
            }
        }
        
        public override void InitData()
        {
            base.InitData();
            
			_gameShops = GetListBaseDataParam<Balancy.Data.SmartObjects.GameShop>("gameShops");
            InitAndSubscribeForParamChange("unnyIdActiveShop", Update_unnyIdActiveShop);
        }
        
        private void Update_unnyIdActiveShop() { _unnyIdActiveShop = GetStringParam("unnyIdActiveShop"); }

        public Data.SmartObjects.ShopSlot FindShopSlot(IntPtr pointer) 
        {
            foreach (var shop in GameShops)
            {
                var shopSlot = shop?.FindShopSlot(pointer);
                if (shopSlot != null)
                    return shopSlot;
            }

            return null;
        }
        
        public Data.SmartObjects.ShopSlot FindShopSlot(string slotId)
        {
            foreach (var shop in GameShops)
            {
                var shopSlot = shop?.FindShopSlot(slotId);
                if (shopSlot != null)
                    return shopSlot;
            }

            return null;
        }
    }
}
