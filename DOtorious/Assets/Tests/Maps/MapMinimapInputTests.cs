using System.Collections;
using Dotorious.Maps;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public class MapMinimapInputTests : InputTestFixture
{
    GameObject hudObject;

    [UnitySetUp] public IEnumerator IsolateFromGameplayScenes()
    {
        Time.timeScale = 1;
        foreach (var name in new[]{"Main","AcornCampaign","Dotorious_SB002_SB006","Presentation"})
        {
            var gameplay = SceneManager.GetSceneByName(name);
            if (!gameplay.IsValid() || !gameplay.isLoaded) continue;
            var isolated = SceneManager.GetSceneByName("MinimapInputTestIsolation");
            if (!isolated.IsValid()) isolated = SceneManager.CreateScene("MinimapInputTestIsolation");
            SceneManager.SetActiveScene(isolated);
            yield return SceneManager.UnloadSceneAsync(gameplay);
        }
    }

    [UnityTearDown] public IEnumerator CleanupMapHUD()
    {
        if (hudObject != null) Object.Destroy(hudObject);
        Time.timeScale = 1;
        yield return null;
    }

    [UnityTest] public IEnumerator MOpensAndEscapeClosesTheMinimap()
    {
        var keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
        hudObject = Object.Instantiate(Resources.Load<GameObject>("Prefabs/UI/MapMinimapHUD"));
        var hud = hudObject.GetComponent<MapMinimapHUD>();
        Press(keyboard.mKey); yield return null; Release(keyboard.mKey);
        Assert.IsTrue(hud.IsOpen); Assert.AreEqual(0, Time.timeScale);
        yield return null;
        Press(keyboard.escapeKey); yield return null; Release(keyboard.escapeKey);
        Assert.IsFalse(hud.IsOpen); Assert.AreEqual(1, Time.timeScale);
        Debug.Log("MAP_KEYBOARD_PASS: M opens; Escape closes; game time restored.");
    }

    [UnityTest] public IEnumerator UnassignedToggleKeyStillAllowsButtons()
    {
        var keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
        hudObject = Object.Instantiate(Resources.Load<GameObject>("Prefabs/UI/MapMinimapHUD"));
        var hud = hudObject.GetComponent<MapMinimapHUD>(); hud.toggleKey = Key.None;
        Press(keyboard.mKey); yield return null; Release(keyboard.mKey);
        Assert.IsFalse(hud.IsOpen);
        hud.openButton.onClick.Invoke(); Assert.IsTrue(hud.IsOpen);
        hud.closeButton.onClick.Invoke(); Assert.IsFalse(hud.IsOpen);
        Debug.Log("MAP_UNASSIGNED_PASS: no keyboard binding; buttons still work without exceptions.");
    }

    [UnityTest] public IEnumerator NestedHUDButtonIsVisibleAndMapOpensInRetainedGameplayScene()
    {
        Time.timeScale = 1;
        yield return SceneManager.LoadSceneAsync("Dotorious_SB002_SB006", LoadSceneMode.Single);
        yield return null;
        var parent=GameObject.Find("IntroCanvas"); Assert.IsNotNull(parent);
        // Install the existing HUD prefab only on this PlayMode instance; never save the authored scene.
        hudObject=Object.Instantiate(Resources.Load<GameObject>("Prefabs/UI/MapMinimapHUD"),parent.transform,false);
        var hud=hudObject.GetComponent<MapMinimapHUD>(); Assert.IsNotNull(hud);
        Canvas.ForceUpdateCanvases();
        var root = hud.GetComponent<RectTransform>();
        root.anchorMin=Vector2.zero; root.anchorMax=Vector2.one;
        root.pivot=new Vector2(.5f,.5f); root.localScale=Vector3.one;
        root.anchoredPosition=Vector2.zero; root.sizeDelta=Vector2.zero;
        Canvas.ForceUpdateCanvases();
        Assert.AreEqual(Vector2.one, root.anchorMax, "Nested canvas lost its stretch override.");
        Assert.Greater(root.rect.width, 300); Assert.Greater(root.rect.height, 300);
        var corners = new Vector3[4]; hud.openButton.GetComponent<RectTransform>().GetWorldCorners(corners);
        Assert.Greater(corners[2].x, corners[0].x);
        Assert.That(corners[0].x, Is.InRange(0, Screen.width));
        Assert.That(corners[0].y, Is.InRange(0, Screen.height));
        Assert.That(corners[2].x, Is.InRange(0, Screen.width));
        Assert.That(corners[2].y, Is.InRange(0, Screen.height));
        hud.openButton.onClick.Invoke(); yield return null;
        Assert.IsTrue(hud.IsOpen); Assert.Greater(hud.VisibleRendererCount, 0);
        Assert.Greater(hud.mapImage.rectTransform.rect.width, 300);
        hud.closeButton.onClick.Invoke(); Assert.IsFalse(hud.IsOpen);
        Debug.Log("MAP_NESTED_HUD_PASS: retained gameplay scene accepts the map HUD prefab; nested button is onscreen; actual map renders.");
    }
}
