using System;
using Balancy.Data;
using Balancy.Data.SmartObjects;
using Balancy.Models.SmartObjects.Analytics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Balancy.Cheats
{
    public class CheatPanel : MonoBehaviour
    {
        private const float REFRESH_RATE = 1f;
        
        [SerializeField] private Button closeButton;
        [SerializeField] private TMP_Text generalInfo;
        [SerializeField] private TMP_Text abTestsInfo;
        [SerializeField] private TMP_Text segmentsInfo;
        [SerializeField] private Button resetButton;
        
        [SerializeField] private Button winLevel;
        [SerializeField] private Button failLevel;
        
        [SerializeField] private TMP_Text statusBranch;
        [SerializeField] private TMP_Text statusDeploy;
        [SerializeField] private TMP_Text statusServerTime;
        [SerializeField] private TMP_Text statusGameTime;

        private float refreshTimeLeft = 0;

        private void Awake()
        {
            closeButton.onClick.AddListener(HideWindow);
            resetButton.onClick.AddListener(ResetProfiles);
            winLevel.onClick.AddListener(OnWinLevelClicked);
            failLevel.onClick.AddListener(OnFailLevelClicked);
            
            Balancy.Actions.Ads.SetAdWatchCallback((callback) => {
                Debug.Log("WATCH AD - FAKE");
                //TODO Implement your ad watch logic here
                callback(true);
            });
        }

        private void OnWinLevelClicked()
        {
            Balancy.API.General.LevelCompleted();
            UpdateData();
        }

        private void OnFailLevelClicked()
        {
            Balancy.API.General.LevelFailed();
            UpdateData();
        }

        private void ResetProfiles()
        {
            Balancy.Profiles.Reset(()=>
            {
                UpdateData();
            });
        }

        private void OnEnable() => Balancy.Callbacks.OnLiveOpsAvailabilityChanged += OnAvailabilityChanged;

        private void OnDisable() => Balancy.Callbacks.OnLiveOpsAvailabilityChanged -= OnAvailabilityChanged;

        private void OnAvailabilityChanged(Callbacks.LiveOpsAvailabilityChangedInfo info)
        {
            // Refresh counts and A/B assignments on the next Update, even between timer ticks.
            refreshTimeLeft = 0;
        }

        private void Update()
        {
            if (!Balancy.Main.IsReadyToUse)
                return;
            
            refreshTimeLeft -= Time.deltaTime;
            if (refreshTimeLeft > 0)
                return;

            refreshTimeLeft = REFRESH_RATE;
            UpdateData();
        }

        private void UpdateData()
        {
            generalInfo.SetText(PrepareGeneralInfoText());
            abTestsInfo.SetText(PrepareABTestsInfoText());
            segmentsInfo.SetText(PrepareSegmentsInfoText());
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            //Never cache this value, to keep it actual
            var status = Balancy.API.GetStatus();
            
            statusBranch.SetText(status.BranchName);
            statusDeploy.SetText(status.Deploy.ToString());
            statusServerTime.SetText(GetHumanReadableTime(status.ServerTime));
            //statusGameTime.SetText(GetHumanReadableTime(status.GameTime));
            statusGameTime.SetText(GetHumanReadableTime(status.LastCloudConfigsUpdate));
        }

        private string GetHumanReadableTime(long unixTime)
        {
            DateTime dateTime = new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc);
            dateTime = dateTime.AddSeconds(unixTime);
            return dateTime.ToShortDateString() + "\n" + dateTime.ToLongTimeString();
        }

        private void HideWindow()
        {
            gameObject.SetActive(false);
        }

        private string PrepareGeneralInfoText()
        {
            UnnyProfile profile = Profiles.System;
            var info = profile.GeneralInfo;
            var smartInfo = profile.SmartInfo;
            return $"UserId:   {info.ProfileId}\n" +
                   $"DeviceId: {info.DeviceId}\n" +
                   $"CustomId: {info.CustomId}\n" +
                   $"AppVersion:        {info.AppVersion}\n" +
                   $"EngineVersion:     {info.EngineVersion}\n" +
                   $"Platform:          {info.PlatformId}\n" +

                   $"Country:           {info.Country}\n" +
                   $"SystemLanguage:    {info.SystemLanguage}\n" +
                   $"GameLocalization:  {info.GameLocalization}\n" +

                   $"Session:           {info.Session}\n" +
                   $"IsNewUser:         {info.IsNewUser}\n" +
                   $"FirstLoginTime:    {info.FirstLoginTime}\n" +
                   $"PlayTime:          {info.PlayTime}\n" +
                   $"TimeSinceInstall:  {info.TimeSinceInstall}\n" +
                   $"TimeSincePurchase: {info.TimeSincePurchase}\n" +

                   $"Level:             {info.Level}\n" +
                   $"WinStreak:         {info.WinStreak}\n" +
                   $"LoseStreak:        {info.LoseStreak}\n" +
                   $"LevelsCompletedThisSession:        {info.LevelsCompletedThisSession}\n" +
                   $"LevelsFailedThisSession:      {info.LevelsFailedThisSession}\n" +
                   
                   $"ActiveEventsCount:       {smartInfo.ActiveEventsCount}\n" +
                   $"ActiveOffersCount:       {smartInfo.ActiveOffersCount}\n" +
                   $"ActiveSingleOffersCount: {smartInfo.ActiveSingleOffersCount}\n" +
                   $"ActiveGroupOffersCount:  {smartInfo.ActiveGroupOffersCount}\n" +

                   $"TrafficSource:     {info.TrafficSource}\n" +
                   $"TrafficCampaign:   {info.TrafficCampaign}\n" +

                   $"DeviceModel:       {info.DeviceModel}\n" +
                   $"DeviceName:        {info.DeviceName}\n" +
                   $"DeviceType:        {info.DeviceType}\n" +
                   $"OperatingSystem:   {info.OperatingSystem}\n" +
                   $"OperatingSystemFamily:   {info.OperatingSystemFamily}\n" +
                   $"SystemMemorySize:  {info.SystemMemorySize}\n";
        }

        private string PrepareABTestsInfoText()
        {
            var info = Profiles.System?.TestsInfo;
            if (info == null)
                return string.Empty;

            string result = string.Empty;
            for (int i = 0; i < info.Tests.Count; i++)
            {
                var assignment = info.Tests[i];
                var test = assignment.Test;
                var variant = assignment.Variant;
                string testLabel = test == null ? "Unavailable test" : $"{test.UnnyId} - {test.Name}";
                result += $"{testLabel}, group = {variant?.Name ?? "Unavailable variant"} -- Finished = {assignment.Finished}\n";
            }

            if (info.AvoidedTests.Length > 0)
            {
                result += "\nAvoided Tests (I'll never join them):\n";
                for (int i = 0; i < info.AvoidedTests.Length; i++)
                {
                    var test = info.AvoidedTests[i];
                    var aTest = CMS.GetModelByUnnyId<Balancy.Models.SmartObjects.Analytics.ABTest>(test);
                    if (aTest != null)
                        result += $"{aTest.UnnyId} - {aTest.Name}\n";
                    else
                        result += $"{test}\n";
                }
            }

            return result;
        }
        
        private string PrepareSegmentsInfoText()
        {
            UnnyProfile profile = Profiles.System;
            var info = profile.SegmentsInfo;
            string result = string.Empty;
            for(int i = 0;i < info.Segments.Count;i++)
            {
                var segment = info.Segments[i];
                if (!segment.IsIn)
                    continue;
                
                result +=
                    $"{segment.Segment?.UnnyId} - {segment.Segment?.Name}, joined at {segment.LastIn}\n";
            }

            return result;
        }
    }
}
