using Balancy.Cheats;
using Balancy.Data.SmartObjects;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Balancy.Tests
{
    public class CheatPanelAvailabilityTests
    {
        [Test]
        public void PrefabRowsHideWhenTheProfileModelCannotBeResolved()
        {
            const string asset = "/CheatPanel/BalancyCheatPanel.prefab";
            string path = "Packages/co.balancy.unity" + asset;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                path = "Assets/Balancy" + asset;
            var prefab = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var eventView = prefab.GetComponentInChildren<EventView>(true);
                var offerView = prefab.GetComponentInChildren<OfferView>(true);
                var groupView = prefab.GetComponentInChildren<OfferGroupView>(true);
                eventView.gameObject.SetActive(true);
                offerView.gameObject.SetActive(true);
                groupView.gameObject.SetActive(true);
                eventView.Init(null, true);
                offerView.Init(new OfferInfo());
                groupView.Init(new OfferGroupInfo());
                Assert.That(eventView.gameObject.activeSelf, Is.False);
                Assert.That(offerView.gameObject.activeSelf, Is.False);
                Assert.That(groupView.gameObject.activeSelf, Is.False);
            }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
        }
    }
}
