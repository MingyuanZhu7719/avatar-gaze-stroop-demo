#if STROOP_TEST_BUILD && UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEditor;

namespace AvatarStroop.Tests
{
    // Explicit opt-in cloud smoke check. No headset, participant, eye provider
    // or recordings. Exam answers and poses are synthetic and local to this test.
    public static class PilotWozCloudProbe
    {
        const double ReceiptBudget=PilotWozLink.MaximumPoseAgeSeconds;
        static string BudgetMs => (ReceiptBudget*1000).ToString("0",CultureInfo.InvariantCulture);

        // Count the Formal window independently of the setup burst and countdown.
        sealed class LiveReceipts
        {
            long sequence=-1;
            double receivedAt;
            internal int Updates,Over300,OverBudget;
            internal double MaxGap;
            internal void Observe(PilotPeerFrame frame)
            {
                if(frame.Sequence==sequence)return;
                if(Updates>0)
                {
                    MaxGap=Math.Max(MaxGap,frame.ReceivedAt-receivedAt);
                    if(frame.ReceivedAt>receivedAt+.300)Over300++;
                    if(frame.ReceivedAt>receivedAt+ReceiptBudget)OverBudget++;
                }
                Updates++;sequence=frame.Sequence;receivedAt=frame.ReceivedAt;
            }
        }

        public static void Run()
        {
            EditorSettings.enterPlayModeOptionsEnabled=true;
            EditorSettings.enterPlayModeOptions=EnterPlayModeOptions.DisableDomainReload;
            EditorApplication.playModeStateChanged+=OnPlayMode;
            EditorApplication.isPlaying=true;
        }
        static void OnPlayMode(PlayModeStateChange state)
        {
            if(state!=PlayModeStateChange.EnteredPlayMode)return;
            EditorApplication.playModeStateChanged-=OnPlayMode;
            int result=1;
            try{Execute();result=0;}
            catch(Exception e){Console.WriteLine("FAIL pilot_cloud "+e.GetType().Name+" "+e.Message);}
            EditorApplication.Exit(result);
        }
        static void Require(bool success,string code)
        {if(!success)throw new InvalidOperationException(code);}
        static void Until(Func<bool> done,Action service,double timeout,string stage)
        {
            var timer=Stopwatch.StartNew();
            while(!done())
            {if(timer.Elapsed.TotalSeconds>timeout)throw new TimeoutException(stage);service();Thread.Sleep(5);}
        }
        static PilotPeerFrame Frame(string key,bool share,string condition)
        {
            // Nonzero pose values even for NoAvatar: the actual wire codec must
            // discard them, rather than relying on callers to clear stale data.
            return new PilotPeerFrame{StateKey=key,Task="InkColour",Phase="Formal",Condition=condition,
                SharePose=share,HeadValid=true,EyeValid=true,Position=new Vec3(.25,1.6,-.5),
                HeadRotation=Rotation.Identity,EyeDirection=new Vec3(0,0,1)};
        }
        static string Milliseconds(double value)
        {return (value*1000).ToString("F1",CultureInfo.InvariantCulture);}
        static void SetupBacklog(PilotWozLink op,PilotWozLink participant,Action service)
        {
            // Simulate a participant whose main thread stalls during XR startup.
            // Keep the operator pumping while more than 64 reliable statuses
            // accumulate on the participant's side of the actual cloud link.
            const int count=96;
            var last=new PilotPeerFrame();
            for(int i=0;i<count;i++)
            {
                last=new PilotPeerFrame{StateKey="waiting:"+i.ToString(CultureInfo.InvariantCulture),Phase="Waiting"};
                Require(op.Send(last),"waiting_status_send");
                op.Service();
                Require(op.Connected,"operator_setup_burst_"+op.Room.FailureReason);
                Thread.Sleep(33);
            }
            // Give the tail of the burst time to travel before dispatch resumes.
            Thread.Sleep(300);
            Until(()=>participant.Latest!=null&&participant.Latest.Sequence==last.Sequence,service,5,"waiting_burst_drain");
            Require(op.Connected&&participant.Connected,"waiting_burst_disconnected");
            var status=participant.Latest;
            PilotPeerFrame pose;
            Require(status.StateKey==last.StateKey&&status.Phase=="Waiting"&&!status.SharePose&&
                !status.HeadValid&&!status.EyeValid&&!status.EchoSequence.HasValue&&
                !participant.TryPose(last.StateKey,ReceiptBudget,out pose),"waiting_burst_stale_pose");
            Require(participant.Superseded>=64&&participant.LongestServiceGap>2,"insufficient_backlog_coverage");
            Console.WriteLine("pilot_cloud setup_backlog_sent="+count+" latest_status=1 connected=1 no_pose=1 superseded="+
                participant.Superseded+" service_gap_ms="+Milliseconds(participant.LongestServiceGap));
        }
        static PilotSession SyntheticExam(MonotonicClock clock,string id,PilotCondition condition)
        {
            for(int slot=0;slot<4;slot++)
            {
                var config=new PilotConfiguration("P001",slot,new[]{PilotTask.InkColour},sessionId:id);
                if(config.Conditions(PilotTask.InkColour)[0]!=condition)continue;
                var session=new PilotSession(config,clock);
                session.BeginTutorial();session.RequestExam();session.BeginExam();
                return session;
            }
            throw new InvalidOperationException("missing_synthetic_allocation_"+condition);
        }
        static void CheckNoAvatar(PilotWozLink link)
        {
            var f=link.Latest;
            Require(!f.SharePose&&!f.HeadValid&&!f.EyeValid&&f.Position.LengthSquared==0&&
                f.EyeDirection.LengthSquared==0,"no_avatar_pose_leak");
            Require(!f.EchoSequence.HasValue&&!f.EchoSentAt.HasValue&&!f.ApplicationRoundTripSeconds.HasValue,
                "no_avatar_echo_leak");
            PilotPeerFrame pose;
            Require(!link.TryPose(f.StateKey,ReceiptBudget,out pose),"no_avatar_pose_admitted");
        }
        static void CheckAutoStart(PilotSession session,PilotWozLink op,PilotWozLink participant,
            MonotonicClock oc,MonotonicClock pc,Action service)
        {
            for(int i=0;i<10;i++)
            {
                session.MarkPresented(session.CurrentTrial.Id);
                Require(session.SubmitPad(session.CurrentTrial.ExpectedPad.Value),"synthetic_exam_response");
            }
            session.Continue();
            Require(session.Phase==PilotPhase.BlockReady,"synthetic_block_ready");
            string key=PilotBlockAdmission.StateKey(session),condition=session.Condition.ToString();
            bool live=session.Condition==PilotCondition.Live;
            var admission=new PilotBlockAdmission();
            var requests=new PilotPeerStatus();var replies=new PilotPeerStatus();
            double nextRequest=0,nextReply=0;
            int displayed=0,lastSeconds=-1;string lastPhase=null;
            bool countdownAck=false,withhold=false,restarted=false;
            double firstStart=0,restartTime=0;
            Until(()=>session.Phase==PilotPhase.Formal,()=>{
                service();
                bool counting=session.IsBlockCountdown;
                int seconds=counting?Math.Max(1,(int)Math.Ceiling(session.CountdownRemaining)):0;
                if(pc.Now>=nextRequest||seconds!=lastSeconds)
                {
                    var request=Frame(key,live,condition);
                    request.Phase=session.Phase.ToString();
                    request.CountdownSeconds=(byte)seconds;
                    Require(participant.Send(request),"ready_request_send_"+condition);
                    lastSeconds=seconds;nextRequest=pc.Now+1.0/30;
                }
                requests.Observe(op.Latest);
                var seen=requests.Current(oc.Now);
                if(seen!=null&&seen.StateKey==key&&seen.Condition==condition)
                {
                    Require(!seen.OperatorReady&&PilotBlockAdmission.CanAcknowledge(seen,true),"bad_request_"+condition);
                    if(!live)CheckNoAvatar(op);
                    else Require(seen.SharePose&&seen.HeadValid&&seen.EyeValid,"live_request_pose");
                    if(restarted&&seen.Phase=="BlockReady")displayed=0;
                    if(seen.Phase=="Countdown"&&seen.CountdownSeconds!=displayed)
                    {
                        Require(seen.CountdownSeconds==(displayed==0?5:displayed-1),"countdown_order_"+condition);
                        displayed=seen.CountdownSeconds;
                    }
                    // Stop renewing one actual NoAvatar countdown lease. Keep
                    // pumping the room and require a new, complete 5..1 cycle.
                    if(!live&&!restarted&&seen.Phase=="Countdown"&&displayed==4)withhold=true;
                    if(!withhold&&(oc.Now>=nextReply||seen.Phase!=lastPhase))
                    {
                        var reply=Frame(seen.StateKey,live,seen.Condition);
                        reply.Task="";reply.Phase=seen.Phase;reply.OperatorReady=true;
                        Require(op.Send(reply),"ready_reply_send_"+condition);
                        lastPhase=seen.Phase;nextReply=oc.Now+1.0/30;
                    }
                }
                replies.Observe(participant.Latest);
                var status=replies.Current(pc.Now);
                var pose=admission.Advance(session,pc.Now,null,participant.Connected,live,status);
                if(withhold&&counting&&session.Phase==PilotPhase.BlockReady)
                {
                    Require(status==null&&participant.Latest!=null&&pc.Now>participant.Latest.ReceivedAt+ReceiptBudget&&
                        session.CurrentTrial==null&&session.BlockIndex==0&&session.BlockAttempt==1&&
                        !session.FormalStartTime.HasValue,"lost_lease_must_not_consume_attempt");
                    Console.WriteLine("pilot_cloud forced_ready_gap_ms="+Milliseconds(pc.Now-participant.Latest.ReceivedAt)+
                        " returned_to_ready=1 formal_trials=0");
                    restarted=true;withhold=false;countdownAck=false;
                    return;
                }
                if(!counting&&!session.IsBlockCountdown)return;
                if(!counting)
                {
                    if(restarted)restartTime=pc.Now;else firstStart=pc.Now;
                    Require(session.CountdownRemaining>4.9,"countdown_not_reset");
                }
                if(status==null||status.StateKey!=key||status.Condition!=condition||!status.OperatorReady||
                    status.CountdownSeconds!=0)
                {
                    var last=participant.Latest;
                    throw new InvalidOperationException("missing_fresh_ready_"+condition+
                        " seconds="+seconds+" last_reply="+(last==null?"none":last.Phase)+
                        " reply_age_ms="+(last==null?"-":Milliseconds(pc.Now-last.ReceivedAt))+
                        " request_age_ms="+(op.Latest==null?"-":Milliseconds(oc.Now-op.Latest.ReceivedAt))+
                        " session_phase="+session.Phase);
                }
                if(!counting)Require(status.Phase=="BlockReady","wrong_admission_phase_"+condition);
                if(status.Phase=="Countdown")countdownAck=true;
                Require(session.Phase!=PilotPhase.BlockReady,"countdown_cancelled_"+condition);
                if(!live){CheckNoAvatar(participant);Require(pose==null,"no_avatar_admitted_pose");}
                else Require(pose!=null&&pose.HeadValid&&pose.EyeValid,"missing_live_ready_pose");
            },15,"automatic_start_"+condition);
            Require(countdownAck&&displayed==1&&session.CurrentTrial!=null,"incomplete_countdown_"+condition);
            if(!live)Require(restarted&&restartTime>firstStart&&session.FormalStartTime.Value-restartTime>=4.99,
                "missing_full_countdown_after_recovery");
            Console.WriteLine("pilot_cloud auto_start="+condition+" ready=1 countdown=5,4,3,2,1 formal=1");
        }
        static void CheckHeadOnly(string role,PilotWozLink link,MonotonicClock clock,string key)
        {
            PilotPeerFrame pose;
            if(!link.TryPose(key,ReceiptBudget,out pose))
                throw new InvalidOperationException("head_only_transport_"+role+"_"+
                    (pose==null?"no_current_snapshot":"age_ms="+Milliseconds(clock.Now-pose.ReceivedAt)));
            Require(!pose.EyeValid&&pose.EyeDirection.LengthSquared==0,"head_only_eye_not_cleared_"+role);
        }
        static void Execute()
        {
            string duration=Environment.GetEnvironmentVariable("STROOP_PILOT_LIVE_SECONDS");
            Require(String.IsNullOrEmpty(duration)||duration=="20"||duration=="120","live_seconds_must_be_20_or_120");
            int liveSeconds=duration=="120"?120:20;
            Console.WriteLine("pilot_cloud requested_live_seconds="+liveSeconds+" receipt_budget_ms="+BudgetMs);
            string appId=null,region=null,issue;
            var config=Environment.GetEnvironmentVariable("STROOP_PHOTON_CONFIG");
            Require(!String.IsNullOrEmpty(config)&&ViveWozPhotonConfiguration.TryLoad(Path.GetDirectoryName(config),out appId,out region,out issue),"configured_local_file_required");
            // Separate monotonic origins; cross-clock subtraction is deliberately
            // absent. The receipt budget applies to local age, never to RTT.
            var oc=new MonotonicClock("synthetic-pilot-o-"+Guid.NewGuid().ToString("N"));
            var pc=new MonotonicClock("synthetic-pilot-p-"+Guid.NewGuid().ToString("N"));
            var overall=Stopwatch.StartNew();
            using(var op=new PilotWozLink(appId,region,oc,true))
            {
                Action operatorService=()=>{op.Service();Require(!op.Room.Terminal,"operator_setup_"+op.Room.FailureReason);};
                Until(()=>op.Room.RoomReady,operatorService,20,"create_room");
                using(var participant=new PilotWozLink(appId,region,pc,false,op.Room.RoomCode))
                {
                    Action service=()=>{
                        op.Service();participant.Service();
                        Require(!op.Room.Terminal&&op.Failure==null,"operator_transport_"+op.Room.FailureReason);
                        Require(!participant.Room.Terminal&&participant.Failure==null,"participant_transport_"+participant.Room.FailureReason);
                    };
                    Until(()=>op.Room.PeerConnected&&participant.Room.PeerConnected,service,20,"join_room");
                    Require(!op.Connected&&!participant.Connected,"implicit_confirmation");
                    Require(!op.Send(Frame("synthetic:0:0",true,"Live"))&&!participant.Send(Frame("synthetic:0:0",true,"Live")),"pose_before_confirmation");
                    op.Room.ConfirmPeer();
                    Until(()=>op.Connected&&participant.Connected,service,10,"confirm_peers");
                    Console.WriteLine("pilot_cloud operator_transport="+op.Transport+" participant_transport="+participant.Transport+
                        " sdk_version="+typeof(Photon.Client.PhotonPeer).Assembly.GetName().Version);
                    Require(op.Transport=="WSS"&&participant.Transport=="WSS","secure_transport_required");
                    Require(!op.Room.OfferAvailable&&!participant.Room.ReadyForOffer,"legacy_setup_exposed");
                    SetupBacklog(op,participant,service);
                    Require(!op.MaxLiveGapSeconds.HasValue&&!participant.MaxLiveGapSeconds.HasValue,"setup_gap_in_live_metrics");

                    var baseline=SyntheticExam(pc,"synthetic-baseline",PilotCondition.NoAvatar);
                    var liveSession=SyntheticExam(pc,"synthetic",PilotCondition.Live);
                    Until(()=>baseline.Phase==PilotPhase.Exam&&liveSession.Phase==PilotPhase.Exam,
                        ()=>{service();baseline.Tick();liveSession.Tick();},10,"synthetic_exam_countdown");
                    CheckAutoStart(baseline,op,participant,oc,pc,service);
                    CheckAutoStart(liveSession,op,participant,oc,pc,service);

                    double next=0;string key=PilotBlockAdmission.StateKey(liveSession);bool dropEyes=false;
                    Action exchange=()=>{
                        service();
                        if(pc.Now>=next)
                        {
                            next=pc.Now+1.0/30;
                            var o=Frame(key,true,"Live");var p=Frame(key,true,"Live");
                            o.EyeValid=p.EyeValid=!dropEyes;
                            Require(op.Send(o)&&participant.Send(p),"live_send");
                        }
                    };
                    Until(()=>op.Latest!=null&&op.Latest.SharePose&&op.Latest.Phase=="Formal"&&
                        participant.Latest!=null&&participant.Latest.SharePose&&participant.Latest.Phase=="Formal",
                        exchange,10,"first_bidirectional_pose");
                    PilotPeerFrame pose;
                    Require(op.TryPose(key,ReceiptBudget,out pose)&&participant.TryPose(key,ReceiptBudget,out pose),"initial_pose_not_current");
                    Require(!op.TryPose("wrong:task:epoch",ReceiptBudget,out pose)&&!participant.TryPose("wrong:task:epoch",ReceiptBudget,out pose),"state_key_not_isolated");
                    var receiptsO=new LiveReceipts();var receiptsP=new LiveReceipts();
                    receiptsO.Observe(op.Latest);receiptsP.Observe(participant.Latest);
                    var live=Stopwatch.StartNew();int expiredO=0,expiredP=0;
                    double previous=pc.Now,maxLoop=0,maxAgeO=0,maxAgeP=0;
                    long echo=-1;var delays=new System.Collections.Generic.List<double>();
                    while(live.Elapsed.TotalSeconds<liveSeconds)
                    {
                        exchange();double now=pc.Now;maxLoop=Math.Max(maxLoop,now-previous);previous=now;
                        var of=op.Latest;var pf=participant.Latest;
                        if(of==null||pf==null||!of.SharePose||!pf.SharePose||!of.EyeValid||!pf.EyeValid)
                            throw new InvalidOperationException("live_flags operator_snapshot="+(of!=null)+
                                " participant_snapshot="+(pf!=null)+" max_local_loop_ms="+Milliseconds(maxLoop)+
                                " max_operator_service_gap_ms="+Milliseconds(op.LongestServiceGap));
                        Require(of.Position.Y==1.6&&pf.EyeDirection.Z==1,"live_payload_changed");
                        if(pf.ApplicationRoundTripSeconds.HasValue&&pf.EchoSequence.Value>echo)
                        {
                            echo=pf.EchoSequence.Value;
                            delays.Add(pf.ApplicationRoundTripSeconds.Value);
                        }
                        receiptsO.Observe(of);receiptsP.Observe(pf);
                        maxAgeO=Math.Max(maxAgeO,oc.Now-of.ReceivedAt);maxAgeP=Math.Max(maxAgeP,pc.Now-pf.ReceivedAt);
                        if(!op.TryPose(key,ReceiptBudget,out pose))expiredO++;
                        if(!participant.TryPose(key,ReceiptBudget,out pose))expiredP++;
                        Thread.Sleep(5);
                    }
                    Console.WriteLine("pilot_cloud live_seconds="+liveSeconds+" operator_updates="+receiptsO.Updates+" participant_updates="+receiptsP.Updates+
                        " max_receipt_age_o_ms="+Milliseconds(maxAgeO)+" max_receipt_age_p_ms="+Milliseconds(maxAgeP)+
                        " max_receive_gap_o_ms="+Milliseconds(receiptsO.MaxGap)+" max_receive_gap_p_ms="+Milliseconds(receiptsP.MaxGap)+
                        " gaps_over_300ms_o="+receiptsO.Over300+" gaps_over_300ms_p="+receiptsP.Over300+
                        " gaps_over_"+BudgetMs+"ms_o="+receiptsO.OverBudget+" gaps_over_"+BudgetMs+"ms_p="+receiptsP.OverBudget+
                        " expired_polls_o="+expiredO+" expired_polls_p="+expiredP+" max_local_loop_ms="+Milliseconds(maxLoop)+
                        " photon_rtt_o_ms="+op.Room.RoundTripMilliseconds+" photon_rtt_p_ms="+participant.Room.RoundTripMilliseconds);
                    Console.WriteLine("pilot_cloud operator_network="+op.NetworkSummary.Replace("\n"," / "));
                    Console.WriteLine("pilot_cloud participant_network="+participant.NetworkSummary.Replace("\n"," / "));
                    Require(op.MaxLiveGapSeconds.HasValue&&participant.MaxLiveGapSeconds.HasValue,"missing_live_gaps");
                    Require(receiptsO.Updates>=5*liveSeconds&&receiptsP.Updates>=5*liveSeconds,"insufficient_bidirectional_updates");
                    Require(delays.Count>=liveSeconds,"insufficient_matched_echoes");
                    delays.Sort();
                    double median=(delays[(delays.Count-1)/2]+delays[delays.Count/2])/2;
                    Console.WriteLine("pilot_cloud matched_echoes="+delays.Count+" application_rtt_median_ms="+Milliseconds(median)+
                        " application_rtt_p95_ms="+Milliseconds(delays[(int)Math.Ceiling(delays.Count*.95)-1])+
                        " application_rtt_p99_ms="+Milliseconds(delays[(int)Math.Ceiling(delays.Count*.99)-1]));
                    dropEyes=true;
                    Until(()=>op.Latest!=null&&participant.Latest!=null&&!op.Latest.EyeValid&&!participant.Latest.EyeValid,exchange,5,"eye_loss");
                    var gap=Stopwatch.StartNew();
                    while(gap.Elapsed.TotalSeconds<1.5)
                    {
                        exchange();
                        CheckHeadOnly("operator",op,oc,key);
                        CheckHeadOnly("participant",participant,pc,key);
                        Thread.Sleep(5);
                    }
                    dropEyes=false;
                    Until(()=>op.Latest!=null&&participant.Latest!=null&&op.Latest.EyeValid&&participant.Latest.EyeValid,exchange,5,"gaze_recovery");
                    Console.WriteLine("pilot_cloud head_only_1500ms=1 recovered=1");

                    Require(op.Send(Frame(key,false,"NoAvatar"))&&participant.Send(Frame(key,false,"NoAvatar")),"status_send");
                    Until(()=>op.Latest.Condition=="NoAvatar"&&participant.Latest.Condition=="NoAvatar",service,5,"no_avatar_status");
                    CheckNoAvatar(op);CheckNoAvatar(participant);
                    Require(!participant.ApplicationRoundTripSeconds.HasValue,"no_avatar_live_rtt");
                    key="synthetic:1:0";next=0;
                    Until(()=>op.Latest.StateKey==key&&participant.Latest.StateKey==key,exchange,5,"new_task_epoch");
                    Require(!op.TryPose("synthetic:0:0",ReceiptBudget,out pose)&&!participant.TryPose("synthetic:0:0",ReceiptBudget,out pose),"old_epoch_pose_admitted");
                    Require(op.TryPose(key,ReceiptBudget,out pose)&&participant.TryPose(key,ReceiptBudget,out pose),"new_epoch_pose_not_current");
                    // Keep servicing socket callbacks while neither peer sends.
                    // Queued last packets may arrive; wait against their actual
                    // latest receipt, not against the time sending was stopped.
                    Until(()=>oc.Now>op.Latest.ReceivedAt+ReceiptBudget&&pc.Now>participant.Latest.ReceivedAt+ReceiptBudget,service,5,"receipt_expiry");
                    Require(!op.TryPose(key,ReceiptBudget,out pose)&&!participant.TryPose(key,ReceiptBudget,out pose),"expired_pose_admitted");
                    Require(expiredO==0&&expiredP==0&&receiptsO.OverBudget==0&&receiptsP.OverBudget==0,
                        "live_continuity_exceeded_"+BudgetMs+"ms_receipt_budget");
                    Console.WriteLine("PASS pilot_cloud handshake=1 bidirectional_live=1 no_avatar_pose_absent=1 state_epoch=1 receipt_expiry_"+BudgetMs+"ms=1 total_seconds="+
                        overall.Elapsed.TotalSeconds.ToString("F1",CultureInfo.InvariantCulture));
                }
            }
        }
    }
}
#endif
