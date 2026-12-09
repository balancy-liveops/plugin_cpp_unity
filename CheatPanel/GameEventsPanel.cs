using Balancy.Cheats;
using Balancy.Data.SmartObjects;
using Balancy.Example;
using Balancy.Models.SmartObjects;
using UnityEngine;

namespace Balancy.CheatPanel
{
    public class GameEventsPanel : MonoBehaviour
    {
        [SerializeField] private GameObject eventPrefab;
        [SerializeField] private RectTransform content;
        
        [SerializeField] private GameObject activeHeaderPrefab;
        [SerializeField] private GameObject notActiveHeaderPrefab;
        
        
        private bool _refreshRequested;

        private void OnAvailabilityChanged(Callbacks.LiveOpsAvailabilityChangedInfo info)
        {
            if (info.ContentKind == Callbacks.LiveOpsContentKind.Event)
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
            Balancy.Callbacks.OnNewEventActivated += OnNewEventActivated;
            Balancy.Callbacks.OnEventDeactivated += OnEventDeactivated;
            Balancy.Callbacks.OnEventRemoved += OnEventDeactivated;
            
            Refresh();
        }
        
        
        private void OnDisable()
        {
            Balancy.Callbacks.OnLiveOpsAvailabilityChanged -= OnAvailabilityChanged;
            Balancy.Callbacks.OnDataUpdated -= OnDataUpdated;
            Balancy.Callbacks.OnNewEventActivated -= OnNewEventActivated;
            Balancy.Callbacks.OnEventDeactivated -= OnEventDeactivated;
            Balancy.Callbacks.OnEventRemoved -= OnEventDeactivated;
        }

        private void OnEventDeactivated(EventInfo eventInfo)
        {
            Refresh();
        }

        private void OnNewEventActivated(EventInfo eventInfo)
        {
            Refresh();
        }

        private void Refresh()
        {
            _refreshRequested = false;
            content.RemoveChildren();
            
            if (!Balancy.Main.IsReadyToUse)
                return;

            var smartInfo = Profiles.System?.SmartInfo;
            if (smartInfo == null) return;
            var activeEvents = smartInfo.GameEvents;
            if (activeEvents.Count > 0)
            {
                var headerItem = Instantiate(activeHeaderPrefab, content);
                headerItem.SetActive(true);
            }
            foreach (var eventInfo in activeEvents)
            {
                var newItem = Instantiate(eventPrefab, content);
                newItem.SetActive(true);
                var offerView = newItem.GetComponent<EventView>();
                offerView.Init(eventInfo.GameEvent, true);
            }

            var allEvents = CMS.GetModels<GameEvent>(true);
            if (allEvents.Length > activeEvents.Count)
            {
                var headerItem = Instantiate(notActiveHeaderPrefab, content);
                headerItem.SetActive(true);

                foreach (var gameEvent in allEvents)
                {
                    if (gameEvent == null || smartInfo.HasGameEvent(gameEvent))
                        continue;
                    
                    var newItem = Instantiate(eventPrefab, content);
                    newItem.SetActive(true);
                    var offerView = newItem.GetComponent<EventView>();
                    offerView.Init(gameEvent, false);
                }
            }
        }
    }
}