using System;
using System.Collections.Generic;
using System.Linq;
using AChen.Duel.Client;
using Cysharp.Threading.Tasks;
using LitMotion;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering.Universal;

namespace AChen.Duel.Presentation
{
    public sealed class BattleSceneController : MonoBehaviour
    {
        [SerializeField] Camera m_camera;
        [SerializeField] UniversalAdditionalCameraData m_mainCameraData;
        [SerializeField] EventSystem m_events;
        [SerializeField] BattleCardView m_cardPrefab;
        [SerializeField] Transform m_cardRoot;
        [SerializeField] BattleZoneView[] m_zones;
        [SerializeField] BattlePhaseDial m_dial;
        [SerializeField] BattleTimerView m_timer;
        [SerializeField] BattlePileView[] m_piles;
        [SerializeField] BattleGraveView[] m_graves;
        [SerializeField] GameObject[] m_playableGuides;
        [SerializeField] BattlePhaseEffects m_phaseEffects;
        [SerializeField] DuelDemoPreset m_preset;
        readonly Dictionary<int,BattleCardView> m_cards=new Dictionary<int,BattleCardView>();
        readonly Dictionary<Collider,int> m_cardHits=new Dictionary<Collider,int>();
        readonly Dictionary<Collider,BattleZoneView> m_zoneHits=new Dictionary<Collider,BattleZoneView>();
        readonly List<RaycastResult> m_uiHits=new List<RaycastResult>();
        readonly IDuelVisibilityPolicy m_visibility=new BattleVisibilityPolicy();
        [SerializeField] BattleAttackArrow m_attackArrow;
        [SerializeField] BattleChainView m_chainView;
        [SerializeField] Transform[] m_directAttackAnchors;
        [SerializeField] float m_retreatDuration=.15f, m_chargeDuration=.18f, m_returnDuration=.22f;
        [SerializeField] float m_retreatDistance=2.5f, m_targetClearance=5f;
        [SerializeField] Ease m_retreatEase=Ease.OutQuad, m_chargeEase=Ease.InQuad, m_returnEase=Ease.OutCubic;
        IDuelPresentationSource m_session;
        BattleCutinView m_cutin;
        readonly UniTaskCompletionSource m_hudReady = new UniTaskCompletionSource();
        readonly BattleHandOrder m_handOrder = new BattleHandOrder();
        readonly BattleMaterialStack m_materials = new BattleMaterialStack();
        readonly BattleBoardChanges m_changes = new();
        readonly Dictionary<int,BattleCardPose> m_startPoses = new(), m_endPoses = new();
        readonly Dictionary<int,float> m_overlayOrder = new();
        readonly List<CardView> m_changedCards = new();
        PointerEventData m_pointerData;
        int m_viewingSeat;
        bool m_subscribed;
        bool m_browsing;
        int m_previewVersion;
        UIFrame m_frame;
        MotionHandle m_motion;
        Action m_finish=delegate { };
        bool m_ready,m_pointerHeld,m_touchCaptured;
        int m_pressedCard,m_hovered,m_selected,m_animationGeneration,m_width,m_height;
        float m_layoutFieldOfView;
        TouchControl m_touch;
        Vector2 m_pointerStart,m_selectedAnchor;
        public IDuelPresentationSource Source=>m_session;
        public float PlaybackSpeed=>m_session is ReplayDuelSession replay ? replay.PlaybackSpeed : 1f;
        public int SelectedCardId=>m_selected;
        public Camera BattleCamera=>m_camera;
        public Camera BattleUICamera=>m_frame.UICamera;
        public Camera CameraForCard(int id)=>m_camera;
        public BattleCardView CardObject(int id)=>m_cards[id];
        public bool AllowDetail=>m_cardPrefab.DisplayProfile.AllowInspect;
        public bool CanInspect(CardView card)=>m_visibility.CanInspect(0,card);
        public Vector3 RegionAnchor(ZoneRef zone)=>zone.Kind==DuelZone.Hand?new Vector3(0,8,zone.Player==0?-28:23):zone.Kind==DuelZone.Material?Vector3.zero:m_zones.First(z=>z.Zone.Equals(zone)).Anchor.position;
        public event Action<int> SelectionChanged=delegate { };
        public event Action<string> Notice=delegate { };
        public event Action<int,Vector2> CardActionsRequested=delegate { };
        public event Action<DuelSelectionOption> ChoiceInspectionRequested=delegate { };
        public void InspectChoice(DuelSelectionOption option)=>ChoiceInspectionRequested(option);
        public void BindCutin(BattleCutinView cutin)=>m_cutin=cutin;
        public void CompleteHudInitialization() => m_hudReady.TrySetResult();
        public Vector2 CardScreenAnchor(int id)
        {
            var card=m_session.Current.Card(id);
            return card.Zone.IsSlot||card.Zone.Kind==DuelZone.Hand
                ? (Vector2)m_camera.WorldToScreenPoint(m_cards[id].ActionWorldAnchor):m_selectedAnchor;
        }
        public async UniTask InitializeAsync(UIFrame frame)
        {
            m_pointerData = new PointerEventData(m_events);
            m_frame=frame;m_mainCameraData.cameraStack.Add(frame.UICamera);m_session=DuelClientSession.Instance.Mode==DuelSessionMode.Offline ? m_preset.CreateLocalSession() : DuelClientSession.Instance.PresentationSource;
            // 这里只建立席位可见的对象。卡面由具体实例在需要显示正面时绑定。
            foreach(var card in m_session.Current.Cards)
            {
                var obj=Instantiate(m_cardPrefab,m_cardRoot); obj.name="Card_"+card.InstanceId;
                obj.Bind(card.InstanceId);
                m_cards.Add(card.InstanceId,obj); m_cardHits.Add(obj.Hitbox,card.InstanceId);
            }
            foreach(var zone in m_zones)m_zoneHits.Add(zone.Hitbox,zone);
            m_viewingSeat=m_session.Current.ViewingSeat; m_handOrder.Update(m_session.Current.Cards);
            m_session.Changed+=OnChanged; m_subscribed=true; m_selected=m_session.Current.Cards.Count>0?m_session.Current.Cards[0].InstanceId:0;
            m_width=Screen.width; m_height=Screen.height;
            m_layoutFieldOfView=m_camera.fieldOfView;
            m_changes.Reset(m_session.Current);
            m_materials.Update(m_session.Current,true);
            Rebuild(false,0); RefreshWorld(m_session.Current);
            m_phaseEffects.Stop();
            frame.ShowPanel(AddressKeys.Prefab.BattleHudPanel,new BattleHudProperties(this));
            await m_hudReady.Task.AttachExternalCancellation(this.GetCancellationTokenOnDestroy());
            m_session.Start(); m_ready=true;
            await SceneTransitionOverlay.FadeOutAsync(this.GetCancellationTokenOnDestroy());
        }
        void Update()
        {
            if(!m_ready)return;
            m_session.Tick(Time.unscaledDeltaTime);
            if(m_motion.IsActive())m_motion.PlaybackSpeed=PlaybackSpeed;
            m_cutin.SetPlaybackSpeed(PlaybackSpeed);
            m_phaseEffects.SetPlaybackSpeed(PlaybackSpeed);
            foreach(var device in InputSystem.devices)
                if(device is Keyboard keyboard&&keyboard.escapeKey.wasPressedThisFrame)
                {if(m_session.Current.Choice.Active)CancelAction();else if(m_frame.IsWindowBusy)m_frame.CloseCurrentWindow();else CancelAction();}
            if((m_width!=Screen.width||m_height!=Screen.height||!Mathf.Approximately(m_layoutFieldOfView,m_camera.fieldOfView))&&!m_session.Current.Animating)
            {m_width=Screen.width;m_height=Screen.height;m_layoutFieldOfView=m_camera.fieldOfView;m_changes.Reset(m_session.Current);Rebuild(false,0);}
            foreach(var device in InputSystem.devices)
            {
                if(device is not Touchscreen screen)continue;
                if(!m_touchCaptured)
                    if(screen.primaryTouch.press.wasPressedThisFrame){m_touch=screen.primaryTouch;m_touchCaptured=true;}
                if(!m_touchCaptured)continue;
                InputPointer(m_touch.position.ReadValue(),m_touch.press.wasPressedThisFrame,m_touch.press.isPressed,m_touch.press.wasReleasedThisFrame);
                if(m_touch.press.wasReleasedThisFrame)m_touchCaptured=false;
                return;
            }
            foreach(var device in InputSystem.devices)
                if(device is Mouse mouse)
                {InputPointer(mouse.position.ReadValue(),mouse.leftButton.wasPressedThisFrame,mouse.leftButton.isPressed,mouse.leftButton.wasReleasedThisFrame);break;}
        }
        public void InputPointer(Vector2 point,bool down,bool held,bool up)
        {
            var state=m_session.Current;
            bool blocked=m_cutin.Playing||m_frame.IsWindowBusy||state.Animating||(state.Choice.Active&&!state.Choice.IsResponse)||OverUI(point);
            if(down)
            {
                if(blocked){ClearPointer();return;}
                m_pointerStart=point;m_pointerHeld=true;m_pressedCard=HitCard(point);
                SetRegionPointer(point,true);
            }
            if(up&&m_pointerHeld)
            {
                bool click=Vector2.Distance(point,m_pointerStart)<=Mathf.Max(8,Screen.height*.012f);
                int pressed=m_pressedCard;ClearPointer();SetRegionPointer(point,false);
                if(blocked||!click)return;
                if(state.HasPendingAction)
                {
                    if(!Physics.Raycast(m_camera.ScreenPointToRay(point),out var targetHit,300))
                    {CancelAction();return;}
                    // 素材仍在原格时，点击卡面也可以选中本次召唤即将腾出的合法格。
                    ZoneRef destination;
                    if(m_zoneHits.TryGetValue(targetHit.collider,out var target))destination=target.Zone;
                    else if(m_cardHits.TryGetValue(targetHit.collider,out var hitId))destination=state.Card(hitId).Zone;
                    else {CancelAction();return;}
                    if(state.PendingAction.Targets.Contains(destination))m_session.Submit(new ConfirmActionTarget(destination));
                    else Notice("请选择黄色标记的可用区域");
                    return;
                }
                if(!state.CanBrowseCards)return;
                if(pressed!=0&&HitCard(point)==pressed){ShowCardActions(pressed,point);return;}
                if(Physics.Raycast(m_camera.ScreenPointToRay(point),out var hit,300))
                {
                    if(hit.collider==m_dial.Hitbox){OpenPhases();return;}
                    if(m_zoneHits.TryGetValue(hit.collider,out var zone)&&!zone.Zone.IsSlot){OpenZone(zone.Zone);return;}
                }
                if(!state.Choice.Active)CancelAction();CloseZone();
            }
            if(!held&&!m_pointerHeld)
            {
                int hovered=blocked||!state.CanBrowseCards?0:HitCard(point);
                if(hovered!=m_hovered)
                {
                    if(m_hovered!=0)m_cards[m_hovered].Hover(false);
                    m_hovered=hovered;
                    if(hovered!=0&&state.Card(hovered).Zone.Kind==DuelZone.Hand&&state.Card(hovered).Owner==0)m_cards[hovered].Hover(true);
                }
                SetRegionPointer(point,false,blocked);
            }
        }
        bool OverUI(Vector2 point)
        {m_uiHits.Clear();m_pointerData.Reset();m_pointerData.position=point;m_events.RaycastAll(m_pointerData,m_uiHits);return m_uiHits.Count>0;}
        int HitCard(Vector2 point)=>Physics.Raycast(m_camera.ScreenPointToRay(point),out var hit,300)&&m_cardHits.TryGetValue(hit.collider,out int id)?id:0;
        void SetRegionPointer(Vector2 point,bool pressed,bool blocked=false)
        {
            ZoneRef hovered=default;
            bool found=false;
            if(!blocked && Physics.Raycast(m_camera.ScreenPointToRay(point),out var hit,300) && m_zoneHits.TryGetValue(hit.collider,out var zone))
            {hovered=zone.Zone;found=true;}
            for(int i=0;i<m_piles.Length;i++)
            {
                var target=m_piles[i].Zone;
                bool active=found&&target.Equals(hovered);m_piles[i].SetHovered(active);m_piles[i].SetPressed(active&&pressed);
            }
            for(int i=0;i<m_graves.Length;i++)
            {
                var target=m_graves[i].Zone;
                bool active=found&&target.Equals(hovered);m_graves[i].SetHovered(active);m_graves[i].SetPressed(active&&pressed);
            }
        }
        void ClearPointer(){m_pointerHeld=false;m_pressedCard=0;}
        public void SelectCard(int id)
        {
            if(!m_session.Current.CanBrowseCards)return;
            if(m_selected!=0){m_cards[m_selected].StopMotion();m_cards[m_selected].SetSelected(false);}
            m_selected=id;m_cards[id].SetSelected(true);SelectionChanged(id);
        }
        public void ShowCardActions(int id)=>ShowCardActions(id,m_camera.WorldToScreenPoint(m_cards[id].ActionWorldAnchor));
        public void ShowCardActions(int id,Vector2 anchor)
        {if(!m_session.Current.CanBrowseCards||!CanInspect(m_session.Current.Card(id)))return;m_selectedAnchor=anchor;SelectCard(id);CardActionsRequested(id,anchor);}
        public void OpenDetail(int id)=>SelectCard(id);
        public void OpenZone(ZoneRef zone) => OpenZoneAsync(zone).Forget();
        async UniTask OpenZoneAsync(ZoneRef zone)
        {
            if(m_cutin.Playing||m_session.Current.Choice.Active||m_session.Current.Animating)return;
            ClearPointer(); int version=++m_previewVersion;
            var cards=await m_session.PreviewZoneAsync(zone,this.GetCancellationTokenOnDestroy());
            if(version!=m_previewVersion||m_session.Current.Choice.Active)return;
            m_browsing=true;
            m_frame.ShowPanel(AddressKeys.Prefab.BattleSelectionPanel,new BattleSelectionProperties(this,zone,cards));
        }
        public void CloseZone()
        {
            m_previewVersion++;
            if(!m_browsing)return;
            m_browsing=false;m_frame.HidePanel(AddressKeys.Prefab.BattleSelectionPanel);
        }
        public void BeginAction(int id,string actionId)
        {
            CloseZone();ClearPointer();m_session.Submit(new BeginCardAction(id,actionId));

        }
        public void OpenPlacement()=>m_frame.OpenWindow(AddressKeys.Prefab.BattleChoiceWindow,new BattleChoiceProperties(this,BattleChoiceKind.ActionPosition));
        public void OpenPhases()
        {if(m_session.Current.CanInteract){CloseZone();m_frame.OpenWindow(AddressKeys.Prefab.BattleChoiceWindow,new BattleChoiceProperties(this,BattleChoiceKind.Phase));}}
        public void OpenPosition()
        {if(m_session.Current.CanInteract){CloseZone();m_frame.OpenWindow(AddressKeys.Prefab.BattleChoiceWindow,new BattleChoiceProperties(this,BattleChoiceKind.Position));}}
        public void PrepareSelectedPlacement()
        {
            CloseZone();m_session.Submit(new BeginDebugPlacement(m_selected));
            if(m_session.Current.HasPendingAction&&m_session.Current.PendingAction.NeedsPosition)OpenPlacement();
        }
        public void CancelAction()
        {
            if(m_cutin.Playing||m_session.Current.Animating)return;
            m_session.Submit(new CancelCardAction());ClearPointer();
            foreach(var card in m_cards.Values)card.SetSelected(false);
        }
        void OnChanged(DuelViewChange change)
        {
            if(change.Kind==DuelChangeKind.Rejected){Notice(change.Message);return;}
            if(change.Kind==DuelChangeKind.Timer){m_timer.Refresh(change.View);return;}
            if(change.Kind is DuelChangeKind.LifePoints or DuelChangeKind.ReplayControl or DuelChangeKind.Connection)return;
            int previousHost=m_materials.HostId(change.InstanceId);
            m_materials.Update(change.View,change.Kind==DuelChangeKind.Reset);
            // 规则逐张发送移入事件。待主卡落场的快照公开目标格后，再以同一条时间线叠放。
            if(change.Kind==DuelChangeKind.Move && m_materials.WaitingForHost(change.InstanceId))
            {m_session.FinishPresentation();return;}
            if(change.Kind==DuelChangeKind.Reset || change.View.ViewingSeat!=m_viewingSeat)
            {
                m_changes.Reset(change.View);
                m_handOrder.Clear();
                m_viewingSeat=change.View.ViewingSeat;
            }
            else m_changes.Compare(change.View, change.Kind is DuelChangeKind.Move or DuelChangeKind.Position ? change.InstanceId : 0);
            if(m_changes.HandsChanged)m_handOrder.Update(change.View.Cards);
            EnsureCards(change);ClearPointer();
            if(change.Kind==DuelChangeKind.Reset)
            {
                CancelAnimations();m_cutin.StopPlayback();m_chainView.Clear();m_attackArrow.Hide();CloseZone();
                if(m_session is ReplayDuelSession replay)replay.RestoreChain(m_chainView);
                m_hovered=0;m_selected=0;
                foreach(var card in m_cards.Values)card.SetSelected(false);
            }
            if(!m_browsing && !change.View.Choice.Active && m_frame.IsPanelOpen(AddressKeys.Prefab.BattleSelectionPanel))m_frame.HidePanel(AddressKeys.Prefab.BattleSelectionPanel);
            if(change.Kind==DuelChangeKind.Effect && change.LinkNumber>0)m_chainView.Add(change);
            if(change.Kind==DuelChangeKind.ChainResolved && change.LinkNumber>0 && m_chainView.Emphasize(change))
            {
                Rebuild(false,0);RefreshWorld(change.View);
                StartAnimation(.4f,_=>{},()=>m_chainView.Remove(change));return;
            }
            if(change.Kind is DuelChangeKind.Move or DuelChangeKind.Position)
            {
                bool move=change.Kind==DuelChangeKind.Move;
                Rebuild(true,change.InstanceId,move && change.Origin.Kind==DuelZone.ExtraDeck && m_materials.IsHost(change.InstanceId),
                    move && change.Origin.Kind==DuelZone.Material ? previousHost : 0);
                RefreshWorld(change.View);return;
            }
            if(change.Kind==DuelChangeKind.Summoned){Rebuild(false,0);RefreshWorld(change.View);PlaySummonAsync(change).Forget();return;}
            if(change.Kind==DuelChangeKind.Attack){PlayAttack(change);return;}
            if(change.Kind==DuelChangeKind.Effect){Rebuild(false,0);RefreshWorld(change.View);PlayEffect(change.InstanceId);return;}
            if(change.Kind is DuelChangeKind.Phase or DuelChangeKind.Turn)
            {Rebuild(false,0);RefreshWorld(change.View);float duration=m_phaseEffects.Begin(change);StartAnimation(duration,_=>{},m_phaseEffects.Stop);return;}
            Rebuild(false,0);RefreshWorld(change.View);
            if(change.View.Choice.Active && m_browsing)CloseZone();
            if(change.View.Choice.Active && !m_frame.IsPanelOpen(AddressKeys.Prefab.BattleSelectionPanel))
                m_frame.ShowPanel(AddressKeys.Prefab.BattleSelectionPanel,new BattleSelectionProperties(this));
            if(change.View.Animating){m_session.FinishPresentation();return;}
            int attacker=m_session.HasAttackPreview?m_session.AttackPreviewSource:0;
            int target=m_session.HasAttackPreview?m_session.AttackPreviewTarget:0;
            if(attacker!=0 && change.View.Card(attacker).Zone.IsSlot && change.View.Card(attacker).Position==CardPosition.FaceUpAttack && change.View.Card(attacker).Owner==change.View.ActivePlayer)
                m_attackArrow.Show(m_cards[attacker].ActionWorldAnchor,AttackDestination(target,attacker));else m_attackArrow.Hide();
            if(change.View.Finished)Notice(change.View.Outcome);
        }
        void EnsureCards(DuelViewChange change)
        {
            var view=change.View;
            foreach(var card in view.Cards)
            {
                if(!m_changes.LayoutChanged(card))continue;
                bool created=false;
                if(!m_cards.TryGetValue(card.InstanceId,out var obj))
                {
                    obj=Instantiate(m_cardPrefab,m_cardRoot);obj.name="Card_"+card.InstanceId;
                    m_cards.Add(card.InstanceId,obj);m_cardHits.Add(obj.Hitbox,card.InstanceId);
                    created=true;
                }
                if(created)
                {
                    obj.Bind(card.InstanceId);
                    var origin=change.Kind==DuelChangeKind.Move && card.InstanceId==change.InstanceId ? change.Origin : card.Zone;
                    var startingCard=new CardView(card.InstanceId,card.Owner,card.Definition,origin,
                        origin.Kind is DuelZone.MainDeck or DuelZone.ExtraDeck ? CardPosition.FaceDown : card.Position,false,Array.Empty<ZoneRef>(),Array.Empty<CardPosition>())
                        {Known=card.Known,HostInstanceId=card.HostInstanceId};
                    if(origin.Kind==DuelZone.Hand)
                    {
                        var previousHand=m_handOrder.Previous(card.Owner);
                        int index=0;
                        while(index<previousHand.Count && previousHand[index]!=card.InstanceId)++index;
                        // 首次公开的对方手牌没有可关联的私有实体，只从原手牌最后一个匿名显示位置移出。
                        obj.SetPose(PoseFor(startingCard,view,Math.Min(index,previousHand.Count-1),previousHand.Count));
                    }
                    else obj.SetPose(PoseFor(startingCard,view));
                }
            }
            if(m_changes.Full)
            {
                foreach(var pair in m_cards)if(!view.TryCard(pair.Key,out _))pair.Value.gameObject.SetActive(false);
            }
            else foreach(int id in m_changes.Removed)m_cards[id].gameObject.SetActive(false);
        }
        async UniTask PlaySummonAsync(DuelViewChange change)
        {
            int generation=m_animationGeneration;
            if(m_cutin.Contains(change.DefinitionId))await m_cutin.PlayOnceAsync(change.DefinitionId,this.GetCancellationTokenOnDestroy());
            if(generation==m_animationGeneration)m_session.FinishPresentation();
        }
        Vector3 AttackDestination(int target,int attacker)=>target==0?m_directAttackAnchors[1-m_session.Current.Card(attacker).Owner].position:m_cards[target].ActionWorldAnchor;
        void PlayAttack(DuelViewChange change)
        {
            CancelAnimations();var obj=m_cards[change.AttackerId];var pose=obj.CapturePose();
            Vector3 destination=AttackDestination(change.TargetId,change.AttackerId);Vector3 direction=(destination-pose.Position).normalized;
            Vector3 retreat=pose.Position-direction*m_retreatDistance;
            Vector3 impact=destination-direction*m_targetClearance;
            float total=m_retreatDuration+m_chargeDuration+m_returnDuration;
            bool impacted=false;
            m_attackArrow.Show(pose.Position,destination);
            StartAnimation(total,t=>
            {
                float elapsed=t*total;Vector3 position;
                if(!impacted && elapsed>=m_retreatDuration+m_chargeDuration)
                {impacted=true;m_session.PresentImpact(change.ImpactLifePoints);}
                if(elapsed<m_retreatDuration)position=Vector3.Lerp(pose.Position,retreat,EaseUtility.Evaluate(elapsed/m_retreatDuration,m_retreatEase));
                else if(elapsed<m_retreatDuration+m_chargeDuration)position=Vector3.Lerp(retreat,impact,EaseUtility.Evaluate((elapsed-m_retreatDuration)/m_chargeDuration,m_chargeEase));
                else position=Vector3.Lerp(impact,pose.Position,EaseUtility.Evaluate((elapsed-m_retreatDuration-m_chargeDuration)/m_returnDuration,m_returnEase));
                obj.SetPose(new BattleCardPose(position,pose.Rotation,pose.PlaneRotation,pose.PivotPosition,pose.Scale,pose.OffsetPosition,pose.OffsetRotation,pose.TurnRotation,pose.Hand));
            },()=>{obj.SetPose(pose);m_attackArrow.Hide();},Ease.Linear);
        }
        BattleCardPose PoseFor(CardView card,DuelView view) => PoseFor(card,view,m_handOrder.IndexOf(card.Owner,card.InstanceId),m_handOrder.Count(card.Owner));
        BattleCardPose PoseFor(CardView card,DuelView view,int handIndex,int handCount)
        {
            if(card.Zone.Kind==DuelZone.Material)
            {
                if(m_materials.WaitingForHost(card.InstanceId))return m_cards[card.InstanceId].CapturePose();
                var host=m_materials.Host(card);
                return BattleMaterialStack.Under(PoseFor(host,view),m_materials.Layer(card),host.MaterialCount);
            }
            float yaw=card.Owner==0?0:180;
            bool hand=card.Zone.Kind==DuelZone.Hand;
            Vector3 position,pivot=Vector3.zero;Quaternion plane=Quaternion.identity,offset=Quaternion.identity;
            if(hand)
            {
                float spacing=card.Owner==0?Mathf.Min(4,42f/Mathf.Max(1,handCount)):Mathf.Min(2.2f,26f/Mathf.Max(1,handCount));float x=(handIndex-(handCount-1)*.5f)*spacing;
                float z=card.Owner==0?-28+(30-m_camera.fieldOfView)*.7f:23-(30-m_camera.fieldOfView)*.7f;
                position=new Vector3(card.Owner==0?x:-x,card.Owner==0?15:5,z);
                plane=Quaternion.Euler(card.Owner==0?-20:20,0,0);
                float abs=Mathf.Abs(x);pivot=new Vector3(0,0,-abs*(abs*.0055f+.08f));
                offset=Quaternion.Euler(0,x*(1.2f-.006f*abs)*(card.Owner==0?1:-1),-10);
                if(card.Owner==1)
                {
                    var ray=m_camera.ViewportPointToRay(new Vector3(.5f,.92f,0));
                    float distance=(5-ray.origin.y)/ray.direction.y;
                    position=new Vector3(x,5,ray.GetPoint(distance).z);
                    plane=Quaternion.identity;pivot=Vector3.zero;offset=Quaternion.identity;
                }
            }
            else
            {
                position=RegionAnchor(card.Zone);
                if(card.Zone.IsSlot)position+=Vector3.up*BattleMaterialStack.Height(card.MaterialCount);
                if(card.Zone.Kind is DuelZone.MainDeck or DuelZone.ExtraDeck)
                {position+=Vector3.up*Mathf.Max(0,view.CountInZone(card.Zone)-1)*.1f;yaw+=card.Zone.Kind==DuelZone.MainDeck?-19.5f:19.5f;}
                if(card.Position is CardPosition.FaceUpDefense or CardPosition.FaceDownDefense)yaw+=90;
            }
            bool face=card.Known&&m_visibility.IsFaceVisible(0,card);
            float scale=hand&&card.Owner==1?.58f:(card.Zone.Kind is DuelZone.SpellTrap or DuelZone.Field) ? .8f : 1;
            return new BattleCardPose(position,Quaternion.Euler(0,yaw,0),plane,pivot,Vector3.one*scale,
                Vector3.zero,offset,Quaternion.Euler(0,0,face?0:180),hand);
        }
        static bool InteractiveZone(CardView card)=>card.Zone.IsSlot||card.Zone.Kind==DuelZone.Hand;
        bool OnBoard(CardView card)=>InteractiveZone(card)||
            card.Zone.Kind==DuelZone.Material&&!m_materials.WaitingForHost(card.InstanceId);

        void Rebuild(bool animate,int changingCard,bool overlay=false,int detachHost=0)
        {
            if(!m_changes.HasChanges && !animate)return;
            var view=m_session.Current;
            ClearPoses();
            for(int i=0;i<view.Cards.Count;i++)
            {
                var card=view.Cards[i];
                if(!m_changes.CardChanged(card))continue;
                var obj=m_cards[card.InstanceId];
                if(!m_changes.LayoutChanged(card))
                {
                    obj.Apply(card,card.Known&&m_visibility.IsFaceVisible(0,card));
                    continue;
                }
                m_changedCards.Add(card);
                obj.StopMotion();
                m_startPoses.Add(card.InstanceId,obj.CapturePose());
                m_endPoses.Add(card.InstanceId,PoseFor(card,view));
                if(!animate)continue;
                obj.gameObject.SetActive(OnBoard(card)||card.InstanceId==changingCard);
                obj.Hitbox.enabled=false;
                obj.Apply(card,card.Known&&m_visibility.IsFaceVisible(0,card));
                if(overlay && card.HostInstanceId==changingCard)
                {
                    m_overlayOrder.Add(card.InstanceId,(float)m_materials.Layer(card)/Mathf.Max(1,m_materials.Host(card).MaterialCount-1));
                    obj.AccentOverlay();
                }
                if((overlay||detachHost!=0)&&card.InstanceId==changingCard)obj.AccentOverlay();
            }
            if(m_changes.ZoneChanged(new ZoneRef(DuelZone.Hand,1)))FitFarHand();
            foreach(var card in m_changedCards)m_cards[card.InstanceId].SetRestPose(m_endPoses[card.InstanceId]);
            if(!animate){FinishMove();return;}
            void Sample(float t)
            {
                foreach(var card in m_changedCards)
                {
                    int id=card.InstanceId;
                    var from=m_startPoses[id];var to=m_endPoses[id];
                    BattleCardPose pose;
                    if(overlay && id==changingCard)pose=BattleMaterialStack.Land(from,to,t);
                    else if(overlay && m_overlayOrder.TryGetValue(id,out float layer))pose=BattleMaterialStack.Gather(from,to,layer,t);
                    else if(detachHost!=0 && id==changingCard)pose=BattleMaterialStack.Detach(from,to,t);
                    else if(detachHost!=0 && id==detachHost)pose=BattleCardPose.Lerp(from,to,Mathf.Clamp01(t*1.6f),.68f);
                    else pose=BattleCardPose.Lerp(from,to,t,id==changingCard?5:0);
                    m_cards[id].SetPose(pose);
                }
            }
            if(overlay||detachHost!=0)StartAnimation(overlay?1.24f:.72f,Sample,FinishMove,Ease.Linear);
            else StartAnimation(.55f,Sample,FinishMove);
        }
        void ClearPoses()
        {
            m_changedCards.Clear();m_startPoses.Clear();m_endPoses.Clear();m_overlayOrder.Clear();
        }
        void FinishMove()
        {
            foreach(var card in m_changedCards)
            {
                var obj=m_cards[card.InstanceId];obj.SetPose(m_endPoses[card.InstanceId]);
                obj.gameObject.SetActive(OnBoard(card));obj.Hitbox.enabled=InteractiveZone(card);
                obj.Apply(card,card.Known&&m_visibility.IsFaceVisible(0,card));
            }
            ClearPoses();
        }
        void FitFarHand()
        {
            var hand=m_handOrder.Cards(1);
            if(hand.Count==0)return;
            float top=float.NegativeInfinity;Vector3 topPoint=Vector3.zero;
            for(int j=0;j<hand.Count;j++)
            {
                int id=hand[j];
                var obj=m_cards[id];obj.SetPose(m_endPoses[id]);
                var bounds=obj.WorldBounds;
                for(int i=0;i<8;i++)
                {
                    var point=bounds.center+Vector3.Scale(bounds.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    float y=m_camera.WorldToViewportPoint(point).y;
                    if(y>top){top=y;topPoint=point;}
                }
                obj.SetPose(m_startPoses[id]);
            }
            if(top>.97f)
            {
                var viewport=m_camera.WorldToViewportPoint(topPoint);viewport.y=.97f;
                var ray=m_camera.ViewportPointToRay(viewport);
                float distance=(topPoint.y-ray.origin.y)/ray.direction.y;
                float shift=ray.GetPoint(distance).z-topPoint.z;
                for(int i=0;i<hand.Count;i++)
                {
                    int id=hand[i];
                    m_endPoses[id]=m_endPoses[id].WithPosition(m_endPoses[id].Position+Vector3.forward*shift);
                }
            }
        }
        void PlayEffect(int id)
        {
            CancelAnimations();var obj=m_cards[id];var card=m_session.Current.Card(id);var pose=obj.CapturePose();
            bool visible=OnBoard(card);
            obj.gameObject.SetActive(true);
            obj.Apply(card,card.Known&&m_visibility.IsFaceVisible(0,card));
            obj.SetEffectAvailable(true);
            Notice("发动效果 · "+LocalizationService.GetText("card."+card.Definition.CardId+".name"));
            StartAnimation(.6f,t=>obj.SetPose(new BattleCardPose(pose.Position+Vector3.up*Mathf.Sin(t*Mathf.PI)*3,pose.Rotation,
                pose.PlaneRotation,pose.PivotPosition,pose.Scale,pose.OffsetPosition,pose.OffsetRotation,pose.TurnRotation,pose.Hand)),
                ()=>{obj.SetPose(pose);obj.Apply(card,card.Known&&m_visibility.IsFaceVisible(0,card));obj.gameObject.SetActive(visible);});
        }
        void StartAnimation(float duration,Action<float> sample,Action finish,Ease ease=Ease.InOutCubic)
        {
            int generation=++m_animationGeneration;m_finish=finish;
            m_motion=LMotion.Create(0f,1f,duration).WithEase(ease).WithOnComplete(()=>
            {if(generation!=m_animationGeneration)return;m_finish();m_finish=delegate{};m_session.FinishPresentation();})
                .Bind(sample).AddTo(this);
            m_motion.PlaybackSpeed=PlaybackSpeed;
        }
        public void SkipAnimation()
        {
            if(m_cutin.Playing||!m_session.Current.Animating)return;
            m_animationGeneration++;m_motion.TryCancel();m_finish();m_finish=delegate{};
            foreach(var card in m_cards.Values)card.StopMotion();m_phaseEffects.Stop();m_session.FinishPresentation();
        }
        void CancelAnimations()
        {m_animationGeneration++;m_motion.TryCancel();m_finish=delegate{};ClearPoses();foreach(var card in m_cards.Values)card.StopMotion();m_phaseEffects.Stop();}
        void RefreshWorld(DuelView view)
        {
            foreach(var zone in m_zones)
            {if(!m_changes.ZoneChanged(zone.Zone))continue;zone.Refresh(view);zone.SetHint(view.HasPendingAction&&!view.PendingAction.NeedsPosition&&view.PendingAction.Targets.Contains(zone.Zone));}
            m_timer.Refresh(view);
            foreach(var pile in m_piles)if(m_changes.ZoneChanged(pile.Zone))pile.Refresh(view);
            foreach(var grave in m_graves)if(m_changes.ZoneChanged(grave.Zone))grave.Refresh(view);
            if(m_changes.PhaseChanged)
            {
                m_dial.Refresh(view,false);
                for(int i=0;i<2;i++)m_playableGuides[i].SetActive(i==view.ActivePlayer);
            }
        }
        void LateUpdate(){if(m_ready)m_chainView.Refresh(this,m_session.Current);}
        void OnDestroy()
        {
            if(!m_subscribed)return;
            CancelAnimations();m_chainView.Clear();m_attackArrow.Hide();m_session.Changed-=OnChanged;
        }
    }
}
