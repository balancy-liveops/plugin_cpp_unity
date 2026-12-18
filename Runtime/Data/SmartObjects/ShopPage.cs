
using System;

namespace Balancy.Data.SmartObjects
{
    public class ShopPage : Balancy.Data.BaseData 
    {
        private string _unnyIdPage;
        /// <summary>Returns null while the referenced model is unavailable in the loaded config.</summary>
        public Balancy.Models.LiveOps.Store.Page Page => GetModelByUnnyId<Balancy.Models.LiveOps.Store.Page>(_unnyIdPage);
        
		private SmartList<Balancy.Data.SmartObjects.ShopSlot> _activeSlots;
		public SmartList<Balancy.Data.SmartObjects.ShopSlot> ActiveSlots => _activeSlots;
        
        public override void InitData()
        {
            base.InitData();
            
			_activeSlots = GetListBaseDataParam<Balancy.Data.SmartObjects.ShopSlot>("activeSlots");
            InitAndSubscribeForParamChange("unnyIdPage", Update_unnyIdPage);
        }
        
        private void Update_unnyIdPage() { _unnyIdPage = GetStringParam("unnyIdPage"); }
        
        public Data.SmartObjects.ShopSlot FindShopSlot(IntPtr pointer)
        {
            foreach (var shopSlot in ActiveSlots)
            {
                if (shopSlot?.Equals(pointer) == true)
                    return shopSlot;
            }

            return null;
        }
        
        public Data.SmartObjects.ShopSlot FindShopSlot(string slotId)
        {
            if (Page == null || string.IsNullOrEmpty(slotId))
                return null;

            foreach (var shopSlot in ActiveSlots)
            {
                if (shopSlot?.Slot?.UnnyId == slotId)
                    return shopSlot;
            }

            return null;
        }
    }
}
