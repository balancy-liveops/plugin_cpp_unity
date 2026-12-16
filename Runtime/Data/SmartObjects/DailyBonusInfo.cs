
using System;
using Balancy.Models.SmartObjects;

namespace Balancy.Data.SmartObjects
{
    public class DailyBonusInfo : Balancy.Data.BaseData 
    {
	    private string _unnyIdDailyBonus;
		private int _dailyRewardCollected;
		private int _dailyRewardCollectTime;
        
		/// <summary>Returns null while the referenced model is unavailable in the loaded config.</summary>
		public Balancy.Models.LiveOps.DailyBonus DailyBonus => GetModelByUnnyId<Balancy.Models.LiveOps.DailyBonus>(_unnyIdDailyBonus);
		
		public int DailyRewardCollected
		{
			get => _dailyRewardCollected;
			// set => SetIntValue("dailyRewardCollected", value);
		}
		public int DailyRewardCollectTime
		{
			get => _dailyRewardCollectTime;
			// set => SetIntValue("dailyRewardCollectTime", value);
		}
        
        public override void InitData()
        {
            base.InitData();
            
            InitAndSubscribeForParamChange("unnyIdDailyBonus", Update_unnyIdDailyBonus);
			InitAndSubscribeForParamChange("dailyRewardCollected", Update_dailyRewardCollected);
			InitAndSubscribeForParamChange("dailyRewardCollectTime", Update_dailyRewardCollectTime);
        }
        
        private void Update_unnyIdDailyBonus() { _unnyIdDailyBonus = GetStringParam("unnyIdDailyBonus"); }
		private void Update_dailyRewardCollected() { _dailyRewardCollected = GetIntParam("dailyRewardCollected"); }
		private void Update_dailyRewardCollectTime() { _dailyRewardCollectTime = GetIntParam("dailyRewardCollectTime"); }

		public Reward[] GetAllRewards() => DailyBonus?.Rewards ?? Array.Empty<Reward>();

		public bool IsNextRewardBonus()
		{
			var bonus = DailyBonus;
			return bonus != null && GetNextRewardNumber() > (bonus.Rewards?.Length ?? 0);
		}

		public Reward GetNextReward()
		{
			var bonus = DailyBonus;
			var next = GetNextRewardNumber();
			if (bonus == null || next <= 0)
				return null;
			var rewards = bonus.Rewards ?? Array.Empty<Reward>();
			return next <= rewards.Length ? rewards[next - 1] : bonus.BonusReward;
		}

		public int GetNextRewardNumber() => DailyRewardCollected + 1;
		
		public Reward ClaimNextReward()
		{
			var reward = GetNextReward();
			if (LibraryMethods.API.balancyDailyBonus_claimNextReward(GetRawPointer()))
				return reward;
			return null;
		}
		
		public int GetSecondsTillTheNextReward() => LibraryMethods.API.balancyDailyBonus_getSecondsTillTheNextReward(GetRawPointer());
		public bool CanClaimNextReward() => LibraryMethods.API.balancyDailyBonus_canClaimNextReward(GetRawPointer());
    }
}
