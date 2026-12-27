using AChen.Duel.Client;
using AChen.Duel.Presentation;
using UnityEditor;
using UnityEngine.UIElements;

namespace AChen.Duel.Editor
{
    internal static class ReplayTimelineInspector
    {
        public static void Build(VisualElement parent)
        {
            var status = new Label();
            var controls = new VisualElement();
            var slider = new SliderInt("回放步骤", 0, 1) { showInputField = true };
            var actions = new UnityEditor.UIElements.Toolbar();
            var details = new Label();
            var turns = new ScrollView();
            parent.Add(status);
            parent.Add(controls);
            controls.Add(slider);
            controls.Add(actions);
            controls.Add(details);
            controls.Add(turns);

            ReplayDuelSession Replay() => (ReplayDuelSession)DuelClientSession.Instance.PresentationSource;
            slider.RegisterValueChangedCallback(evt => Replay().Seek(evt.newValue));
            actions.Add(new Button(() => Replay().StepBy(-1)) { text = "上一步" });
            var play = new Button(() => Replay().TogglePause());
            actions.Add(play);
            actions.Add(new Button(() => Replay().StepBy(1)) { text = "下一步" });
            var speed = new Button(() => Replay().CyclePlaybackSpeed());
            actions.Add(speed);
            actions.Add(new Button(() => Replay().SwitchView()) { text = "切换视角" });
            actions.Add(new Button(() =>
            {
                var replay = Replay();
                DuelDebugWindow.SaveBoard(replay.EditorSnapshot(0), replay.EditorSnapshot(1));
            }) { text = "另存为自定义场面" });

            ReplayDuelSession displayed = null;
            void Refresh()
            {
                bool active = EditorApplication.isPlaying && DuelClientSession.Instance.Mode == DuelSessionMode.Replay;
                controls.SetEnabled(active);
                if (!active)
                {
                    status.text = "请在运行模式下进入决斗大厅，打开回放查看，选择一局播放。";
                    details.text = "";
                    turns.Clear();
                    displayed = null;
                    return;
                }

                var replay = Replay();
                if (displayed != replay)
                {
                    displayed = replay;
                    slider.highValue = replay.Length;
                    turns.Clear();
                    foreach (int position in replay.TurnStarts)
                        turns.Add(new Button(() => replay.Seek(position)) { text = $"回合 {replay.TurnAt(position)}  ·  第 {position} 步" });
                }
                slider.SetValueWithoutNotify(replay.Position);
                status.text = $"{replay.Progress}  ·  {BattleLabels.Phase(replay.Current.Phase)}  ·  席位 {replay.Current.ViewingSeat + 1}";
                play.text = replay.AtEnd ? "重播" : replay.Paused ? "播放" : "暂停";
                speed.text = replay.PlaybackSpeed + "×";
                var snapshot = replay.EditorSnapshot(replay.Current.ViewingSeat);
                details.text = $"生命值 {snapshot.Players[0].LifePoints} / {snapshot.Players[1].LifePoints}  ·  连锁 {snapshot.Chain.Length}  ·  {replay.OperationHint}";
            }
            Refresh();
            controls.schedule.Execute(Refresh).Every(150);
        }
    }
}
