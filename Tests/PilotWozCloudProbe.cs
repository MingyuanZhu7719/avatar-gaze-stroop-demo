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
    // Explicit opt-in cloud smoke check. No headset, participant, eye provider,
    // answers or recordings. All pose values below are synthetic constants.
    public static class PilotWozCloudProbe
    {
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
                !participant.TryPose(last.StateKey,.3,out pose),"waiting_burst_stale_pose");
            Require(participant.Superseded>=64&&participant.LongestServiceGap>2,"insufficient_backlog_coverage");
            Console.WriteLine("pilot_cloud setup_backlog_sent="+count+" latest_status=1 connected=1 no_pose=1 superseded="+
                participant.Superseded+" service_gap_ms="+Milliseconds(participant.LongestServiceGap));
        }
        static void CheckHeadOnly(string role,PilotWozLink link,MonotonicClock clock,string key)
        {
            PilotPeerFrame pose;
            if(!link.TryPose(key,.3,out pose))
                throw new InvalidOperationException("head_only_transport_"+role+"_"+
                    (pose==null?"no_current_snapshot":"age_ms="+Milliseconds(clock.Now-pose.ReceivedAt)));
            Require(!pose.EyeValid&&pose.EyeDirection.LengthSquared==0,"head_only_eye_not_cleared_"+role);
        }
        static void Execute()
        {
            string appId=null,region=null,issue;
            var config=Environment.GetEnvironmentVariable("STROOP_PHOTON_CONFIG");
            Require(!String.IsNullOrEmpty(config)&&ViveWozPhotonConfiguration.TryLoad(Path.GetDirectoryName(config),out appId,out region,out issue),"configured_local_file_required");
            // Separate monotonic origins; cross-clock subtraction is deliberately
            // absent. The 300 ms checks below concern local receipt age only.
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
                    Require(!op.Room.OfferAvailable&&!participant.Room.ReadyForOffer,"legacy_setup_exposed");
                    SetupBacklog(op,participant,service);

                    double next=0;string key="synthetic:0:0";bool dropEyes=false;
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
                    Until(()=>op.Latest!=null&&op.Latest.SharePose&&participant.Latest!=null&&participant.Latest.SharePose,
                        exchange,10,"first_bidirectional_pose");
                    PilotPeerFrame pose;
                    Require(op.TryPose(key,.3,out pose)&&participant.TryPose(key,.3,out pose),"initial_pose_not_current");
                    Require(!op.TryPose("wrong:task:epoch",.3,out pose)&&!participant.TryPose("wrong:task:epoch",.3,out pose),"state_key_not_isolated");
                    var live=Stopwatch.StartNew();long lastO=-1,lastP=-1;int receivedO=0,receivedP=0,expiredO=0,expiredP=0;
                    double previous=pc.Now,maxLoop=0,maxAgeO=0,maxAgeP=0,lastReceiptO=-1,lastReceiptP=-1,maxGapO=0,maxGapP=0;
                    long echo=-1;var delays=new System.Collections.Generic.List<double>();
                    while(live.Elapsed.TotalSeconds<20)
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
                        if(of.Sequence!=lastO){lastO=of.Sequence;receivedO++;if(lastReceiptO>=0)maxGapO=Math.Max(maxGapO,of.ReceivedAt-lastReceiptO);lastReceiptO=of.ReceivedAt;}
                        if(pf.Sequence!=lastP){lastP=pf.Sequence;receivedP++;if(lastReceiptP>=0)maxGapP=Math.Max(maxGapP,pf.ReceivedAt-lastReceiptP);lastReceiptP=pf.ReceivedAt;}
                        maxAgeO=Math.Max(maxAgeO,oc.Now-of.ReceivedAt);maxAgeP=Math.Max(maxAgeP,pc.Now-pf.ReceivedAt);
                        if(!op.TryPose(key,.3,out pose))expiredO++;
                        if(!participant.TryPose(key,.3,out pose))expiredP++;
                        Thread.Sleep(5);
                    }
                    Console.WriteLine("pilot_cloud live_seconds=20 operator_updates="+receivedO+" participant_updates="+receivedP+
                        " max_receipt_age_o_ms="+Milliseconds(maxAgeO)+" max_receipt_age_p_ms="+Milliseconds(maxAgeP)+
                        " max_receive_gap_o_ms="+Milliseconds(maxGapO)+" max_receive_gap_p_ms="+Milliseconds(maxGapP)+
                        " expired_polls_o="+expiredO+" expired_polls_p="+expiredP+" max_local_loop_ms="+Milliseconds(maxLoop)+
                        " photon_rtt_o_ms="+op.Room.RoundTripMilliseconds+" photon_rtt_p_ms="+participant.Room.RoundTripMilliseconds);
                    Require(receivedO>=100&&receivedP>=100,"insufficient_bidirectional_updates");
                    Require(delays.Count>=20,"insufficient_matched_echoes");
                    delays.Sort();
                    Console.WriteLine("pilot_cloud matched_echoes="+delays.Count+" application_rtt_median_ms="+Milliseconds(delays[delays.Count/2]));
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
                    foreach(var link in new[]{op,participant})
                    {
                        var f=link.Latest;
                        Require(!f.SharePose&&!f.HeadValid&&!f.EyeValid&&f.Position.X==0&&f.Position.Y==0&&f.Position.Z==0&&
                            f.EyeDirection.X==0&&f.EyeDirection.Y==0&&f.EyeDirection.Z==0,"no_avatar_pose_leak");
                        Require(!f.EchoSequence.HasValue&&!f.EchoSentAt.HasValue,"no_avatar_echo_leak");
                        Require(!link.TryPose(key,.3,out pose),"no_avatar_pose_admitted");
                    }
                    key="synthetic:1:0";next=0;
                    Until(()=>op.Latest.StateKey==key&&participant.Latest.StateKey==key,exchange,5,"new_task_epoch");
                    Require(!op.TryPose("synthetic:0:0",.3,out pose)&&!participant.TryPose("synthetic:0:0",.3,out pose),"old_epoch_pose_admitted");
                    Require(op.TryPose(key,.3,out pose)&&participant.TryPose(key,.3,out pose),"new_epoch_pose_not_current");
                    // Keep servicing socket callbacks while neither peer sends.
                    // Queued last packets may arrive; wait against their actual
                    // latest receipt, not against the time sending was stopped.
                    Until(()=>oc.Now-op.Latest.ReceivedAt>.35&&pc.Now-participant.Latest.ReceivedAt>.35,service,5,"receipt_expiry");
                    Require(!op.TryPose(key,.3,out pose)&&!participant.TryPose(key,.3,out pose),"expired_pose_admitted");
                    Require(expiredO==0&&expiredP==0,"live_continuity_exceeded_300ms_receipt_budget");
                    Console.WriteLine("PASS pilot_cloud handshake=1 bidirectional_live=1 no_avatar_pose_absent=1 state_epoch=1 receipt_expiry_300ms=1 total_seconds="+
                        overall.Elapsed.TotalSeconds.ToString("F1",CultureInfo.InvariantCulture));
                }
            }
        }
    }
}
#endif
