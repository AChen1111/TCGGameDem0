using AChen.Duel.Presentation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static partial class BattleSceneBuilder
{
    static void ConfigureTimeline(BattleHudPanel hud, RectTransform parent)
    {
        var timeline = Image("ReplayTimeline", parent, 0, 0, 0, 54, new Color(.025f,.064f,.094f,.96f));
        var root = timeline.rectTransform;
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.right;
        root.offsetMin = new Vector2(22,16); root.offsetMax = new Vector2(-672,70);
        Ref(hud, "m_replayTimeline", root);
        void Control(string field, string label, float x, bool right)
        {
            var button = Button(field,root,x,2,94,50,label);
            button.name = "Replay" + char.ToUpperInvariant(field[2]) + field.Substring(3);
            button.transform.GetChild(0).name = button.name + "Label";
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = right ? Vector2.one : Vector2.up;
            Ref(hud, field, button);
        }
        Control("m_turnBack", "上回合", 2, false);
        Control("m_stepBack", "上一步", 100, false);
        Control("m_stepForward", "下一步", -194, true);
        Control("m_turnForward", "下回合", -96, true);
        var progress = Text("ReplayProgress",root,0,0,220,24,"",18);
        progress.rectTransform.anchorMin = progress.rectTransform.anchorMax = progress.rectTransform.pivot = new Vector2(.5f,1);
        progress.alignment = TextAlignmentOptions.Center;
        Ref(hud,"m_replayProgress",progress);

        var bar = Image("ReplaySlider",root,0,0,0,0,Color.clear);
        bar.raycastTarget = true;
        Stretch(bar.rectTransform);
        bar.rectTransform.offsetMin = new Vector2(211,0);
        bar.rectTransform.offsetMax = new Vector2(-211,-19);
        var rail = Image("Track",bar.transform,0,0,0,0,new Color(.18f,.29f,.38f));
        Stretch(rail.rectTransform);
        rail.rectTransform.offsetMin = new Vector2(0,14);
        rail.rectTransform.offsetMax = new Vector2(0,-14);
        var fill = Image("Progress",rail.transform,0,0,0,0,new Color(.23f,.9f,.82f));
        Stretch(fill.rectTransform);
        var handle = Image("Handle",bar.transform,0,0,12,20,new Color(.95f,1f,.78f));
        handle.rectTransform.pivot = new Vector2(.5f,.5f);
        handle.rectTransform.sizeDelta = new Vector2(12,-15);
        var slider = bar.gameObject.AddComponent<Slider>();
        slider.wholeNumbers = true;
        slider.targetGraphic = handle;
        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        Ref(hud,"m_replaySlider",slider);
        root.gameObject.SetActive(false);
    }

    static void ConfigureNameControls(BattleSelectionPanel panel)
    {
        var so = new SerializedObject(panel);
        RectTransform PlaceControl(string field, float anchor, float x, float width)
        {
            var rect = (RectTransform)((Component)so.FindProperty(field).objectReferenceValue).transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(anchor,1);
            rect.sizeDelta = new Vector2(width,34);
            rect.anchoredPosition = new Vector2(x,-44);
            return rect;
        }
        var search = PlaceControl("m_search",0,24,-296);
        search.anchorMax = Vector2.one;
        var text = (RectTransform)search.GetChild(0);
        Stretch(text);
        text.offsetMin = new Vector2(10,0);
        text.offsetMax = new Vector2(-10,0);
        PlaceControl("m_previous",1,-190,70);
        PlaceControl("m_page",1,-94,96);
        PlaceControl("m_next",1,-24,70);
        var input = (TMP_InputField)so.FindProperty("m_search").objectReferenceValue;
        var placeholder = UnityEngine.Object.Instantiate(input.textComponent, search, false);
        placeholder.name = "SearchPlaceholder";
        placeholder.color = new Color(.63f, .73f, .8f);
        placeholder.text = "搜索卡名或 ID";
        placeholder.raycastTarget = false;
        input.placeholder = placeholder;
        foreach (var (field, label) in new[] { ("m_TxtPrevious","上页"), ("m_TxtNext","下页") })
        {
            var caption = (TMP_Text)so.FindProperty(field).objectReferenceValue;
            Stretch(caption.rectTransform);
            caption.alignment = TextAlignmentOptions.Center;
            caption.text = label;
        }
    }
}
