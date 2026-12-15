using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotWozLinkTests
    {
        static PilotPeerFrame Frame()
        {return new PilotPeerFrame{Sequence=1,SentAt=10,ReceivedAt=20,StateKey="pilot-session:2:7",Task="InkColour",Phase="Formal",Condition="Live",
            SharePose=true,HeadValid=true,EyeValid=true,Position=new Vec3(.1,1.6,2),HeadRotation=Rotation.Identity,EyeDirection=new Vec3(0,0,1)};}
        static byte[] Raw(string key="pilot:0:0",string task="InkColour",string phase="Formal",string condition="Live",byte share=1,byte head=1,byte eye=1,
            double x=0,double qw=1,double gazeZ=1,byte echo=0,long sequence=0,double sentAt=0)
        {
            using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms,Encoding.UTF8))
            {
                w.Write(0x32545043);w.Write(1L);w.Write(10.0);w.Write(key);w.Write(task);w.Write(phase);w.Write(condition);
                w.Write(share);w.Write(head);w.Write(eye);
                if(share!=0){w.Write(x);w.Write(1.6);w.Write(0.0);w.Write(0.0);w.Write(0.0);w.Write(0.0);w.Write(qw);w.Write(0.0);w.Write(0.0);w.Write(gazeZ);w.Write(echo);}
                if(echo!=0){w.Write(sequence);w.Write(sentAt);}
                return ms.ToArray();
            }
        }
        static bool Decode(byte[] bytes){PilotPeerFrame frame;return PilotWozLink.TryDecode(bytes,bytes.Length,out frame);}
        public static void Register(TestSuite suite)
        {
            suite.Run("Pilot pose codec roundtrips exact head gaze and session block epoch",()=>{
                var bytes=PilotWozLink.Encode(Frame());PilotPeerFrame decoded;Check.True(PilotWozLink.TryDecode(bytes,bytes.Length,out decoded));
                Check.Equal("pilot-session:2:7",decoded.StateKey);Check.Equal("Live",decoded.Condition);Check.Equal("InkColour",decoded.Task);
                Check.Equal(1L,decoded.Sequence);Check.Equal(10.0,decoded.SentAt);Check.Equal(0.0,decoded.ReceivedAt);
                Check.True(decoded.SharePose&&decoded.HeadValid&&decoded.EyeValid);Check.Near(1.6,decoded.Position.Y);Check.True(decoded.HeadRotation.IsUnit&&decoded.EyeDirection.IsUnit);
            });
            suite.Run("Pilot No-avatar packets omit all head and eye coordinates",()=>{
                var first=Frame();first.SharePose=false;first.Condition="NoAvatar";var a=PilotWozLink.Encode(first);
                var second=Frame();second.SharePose=false;second.Condition="NoAvatar";second.Position=new Vec3(93,88,77);second.HeadRotation=new Rotation(1,2,3,4);second.EyeDirection=new Vec3(9,8,7);
                var b=PilotWozLink.Encode(second);Check.True(a.SequenceEqual(b));PilotPeerFrame decoded;
                Check.True(PilotWozLink.TryDecode(a,a.Length,out decoded));Check.True(!decoded.SharePose&&!decoded.HeadValid&&!decoded.EyeValid);
                Check.Near(0,decoded.Position.LengthSquared);Check.True(a.Length<PilotWozLink.Encode(Frame()).Length);
            });
            suite.Run("Pilot renderer cannot receive shared pose during non-Live conditions or training",()=>{
                foreach(var condition in new[]{"Yoked","SustainedGaze","NoAvatar",""})
                {var frame=Frame();frame.Condition=condition;Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));Check.True(!Decode(Raw(condition:condition)));}
                foreach(var phase in new[]{"Tutorial","Exam","Questionnaire","Rest","Ended","Waiting"})
                {var frame=Frame();frame.Phase=phase;Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));Check.True(!Decode(Raw(phase:phase)));}
            });
            suite.Run("Pilot waiting and terminal status contain no biometric payload",()=>{
                var waiting=new PilotPeerFrame{StateKey="waiting",Phase="Waiting"};var bytes=PilotWozLink.Encode(waiting);Check.True(Decode(bytes));
                var ended=Frame();ended.SharePose=false;ended.Phase="Ended";ended.Condition="";ended.Task="";Check.True(Decode(PilotWozLink.Encode(ended)));
            });
            suite.Run("Pilot invalid eye flags preserve head and clear stale eye coordinates",()=>{
                var frame=Frame();frame.EyeValid=false;frame.EyeDirection=new Vec3(Double.NaN,0,0);var bytes=PilotWozLink.Encode(frame);PilotPeerFrame decoded;
                Check.True(PilotWozLink.TryDecode(bytes,bytes.Length,out decoded));Check.True(decoded.HeadValid&&!decoded.EyeValid);Check.Near(0,decoded.EyeDirection.LengthSquared);
                frame.HeadValid=false;frame.HeadRotation=new Rotation(Double.NaN,0,0,0);frame.Position=new Vec3(Double.NaN,0,0);bytes=PilotWozLink.Encode(frame);
                Check.True(PilotWozLink.TryDecode(bytes,bytes.Length,out decoded));Check.True(!decoded.HeadValid&&!decoded.EyeValid);Check.True(decoded.HeadRotation.IsUnit);
            });
            suite.Run("Pilot codec rejects malformed vectors flags and trailing bytes",()=>{
                foreach(var bytes in new[]{Raw(x:Double.NaN),Raw(x:1001),Raw(qw:0),Raw(gazeZ:0),Raw(eye:1,head:0),Raw(share:0,head:1),Raw(share:2),Raw(head:2),Raw(eye:2)})Check.True(!Decode(bytes));
                Check.True(!Decode(Raw().Concat(new byte[]{0}).ToArray()));Check.True(!Decode(Raw().Take(Raw().Length-1).ToArray()));
                var frame=Frame();frame.Sequence=-1;Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));frame.Sequence=0;frame.SentAt=Double.NaN;Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(frame));
            });
            suite.Run("Pilot codec bounds strings before decoding and rejects unknown task content",()=>{
                Check.True(!Decode(Raw(key:new string('a',201))));Check.True(!Decode(Raw(task:"RED shown in green")));Check.True(!Decode(Raw(phase:"999")));Check.True(!Decode(Raw(condition:"0")));
                Check.True(!Decode(Raw(key:"session\nanswer=red")));
                var malformed=Raw();malformed[20]=255;malformed[21]=255;malformed[22]=255;malformed[23]=255;malformed[24]=127;Check.True(!Decode(malformed));
                malformed=Raw();malformed[21]=255;Check.True(!Decode(malformed)); // malformed UTF8 in first string
                PilotPeerFrame f;Check.True(!PilotWozLink.TryDecode(new byte[PilotWozLink.MaximumPacketBytes+1],PilotWozLink.MaximumPacketBytes+1,out f));
            });
            suite.Run("Pilot pose lease matches epoch and stops after 300ms without legacy task-proof extension",()=>{
                var frame=Frame();
                foreach(double age in new[]{0,.149,.151,.299,.3})Check.True(PilotWozLink.PoseCurrent(frame,frame.StateKey,20+age,.3));
                Check.True(!PilotWozLink.PoseCurrent(frame,frame.StateKey,20.3001,.3));
                Check.True(!PilotWozLink.PoseCurrent(frame,"pilot-session:2:8",20.1,.3));
                Check.True(!PilotWozLink.PoseCurrent(frame,frame.StateKey,19.9,.3));
                foreach(double age in new[]{.301,.75,Double.PositiveInfinity,Double.NaN,0,-1})Check.True(!PilotWozLink.PoseCurrent(frame,frame.StateKey,20.1,age));
                frame.HeadValid=false;Check.True(!PilotWozLink.PoseCurrent(frame,frame.StateKey,20.1,.3));
            });
            suite.Run("Pilot pose echo measures application round trip on participant clock only",()=>{
                var sent=new PilotPoseEcho();var participant=Frame();sent.Sent(participant);
                var reply=Frame();reply.Task="";reply.Sequence=98;reply.SentAt=20.03;
                PilotPoseEcho.Prepare(reply,participant);
                var bytes=PilotWozLink.Encode(reply);PilotPeerFrame decoded;
                Check.True(PilotWozLink.TryDecode(bytes,bytes.Length,out decoded));
                Check.Equal(1L,decoded.EchoSequence.Value);Check.Equal(10.0,decoded.EchoSentAt.Value);
                Check.True(!decoded.ApplicationRoundTripSeconds.HasValue);
                decoded.ReceivedAt=10.24;sent.Match(decoded);Check.Near(.24,decoded.ApplicationRoundTripSeconds.Value);
                Check.Equal(98L,decoded.Sequence);Check.Near(20.03,decoded.SentAt);
                PilotPoseEcho.Prepare(decoded,null);
                Check.True(!decoded.EchoSequence.HasValue&&!decoded.EchoSentAt.HasValue&&!decoded.ApplicationRoundTripSeconds.HasValue);
            });
            suite.Run("Pilot echo cannot cross status, epoch, phase or head freshness boundaries",()=>{
                foreach(var change in new Action<PilotPeerFrame>[] {
                    f=>f.StateKey="pilot-session:2:8",f=>f.Task="VisualSearch",f=>f.Phase="Countdown",
                    f=>f.HeadValid=false,f=>f.SharePose=false,f=>f.ReceivedAt=19.69,f=>f.ReceivedAt=20.1})
                {
                    var participant=Frame();var reply=Frame();reply.SentAt=20;
                    PilotPoseEcho.Prepare(reply,participant);Check.True(reply.EchoSequence.HasValue);
                    change(participant);PilotPoseEcho.Prepare(reply,participant);Check.True(!reply.EchoSequence.HasValue);
                }
                var status=Frame();status.SentAt=20;PilotPoseEcho.Prepare(status,Frame());
                status.SharePose=false;status.Condition="NoAvatar";PilotPoseEcho.Prepare(status,Frame());
                Check.True(!status.EchoSequence.HasValue&&!status.EchoSentAt.HasValue);
                Check.True(Decode(PilotWozLink.Encode(status)));
            });
            suite.Run("Pilot echoes require a verified local send and ignore expired receipts",()=>{
                foreach(var change in new Action<PilotPeerFrame>[] {
                    f=>f.EchoSequence=2,f=>f.EchoSentAt=9.99,f=>f.ReceivedAt=9.9,
                    f=>f.StateKey="new-block",f=>f.Phase="BlockReady"})
                {
                    var sent=new PilotPoseEcho();var participant=Frame();sent.Sent(participant);
                    var reply=Frame();reply.SentAt=20;PilotPoseEcho.Prepare(reply,participant);change(reply);
                    sent.Match(reply);Check.True(!reply.EchoSequence.HasValue&&!reply.ApplicationRoundTripSeconds.HasValue);
                    Check.True(reply.HeadValid&&reply.EyeValid);
                }
                foreach(bool status in new[]{true,false})
                {
                    var sent=new PilotPoseEcho();var participant=Frame();sent.Sent(participant);
                    var reply=Frame();reply.SentAt=20;PilotPoseEcho.Prepare(reply,participant);
                    for(int i=1;i<=(status?2:128);i++)
                    {var next=Frame();next.Sequence+=i;next.SharePose=!status||i>1;sent.Sent(next);}
                    sent.Match(reply);Check.True(!reply.ApplicationRoundTripSeconds.HasValue);
                }
            });
            suite.Run("Pilot codec rejects malformed or non-pose echoes and old packets",()=>{
                Check.True(Decode(Raw(echo:1)));
                foreach(var bytes in new[]{Raw(echo:2),Raw(echo:1,sequence:-1),Raw(echo:1,sentAt:-1),
                    Raw(echo:1,sentAt:Double.NaN),Raw(echo:1,sentAt:Double.PositiveInfinity),Raw(echo:1,head:0,eye:0),
                    Raw(share:0,head:0,eye:0,echo:1)})Check.True(!Decode(bytes));
                var old=Raw();old[3]=0x31;Check.True(!Decode(old));
                var incomplete=Frame();incomplete.EchoSequence=1;
                Check.Throws<ArgumentException>(()=>PilotWozLink.Encode(incomplete));
            });
            suite.Run("Pilot peer roles and application version are isolated from legacy pairing",()=>{
                var hello=new[]{"avatar-contingency-pilot-2","operator","00000000000000000000000000000001","peer-clock"};
                Check.True(ViveWozPhotonSession.ValidPilotPeerHello(hello,true));Check.True(!ViveWozPhotonSession.ValidPilotPeerHello(hello,false));
                Check.True(!ViveWozPhotonSession.ValidPeerHello(hello,true));
                hello[0]="avatar-woz-photon-3";Check.True(ViveWozPhotonSession.ValidPeerHello(hello,true));Check.True(!ViveWozPhotonSession.ValidPilotPeerHello(hello,true));
                hello[0]="avatar-contingency-pilot-1";Check.True(!ViveWozPhotonSession.ValidPilotPeerHello(hello,true));
                foreach(var malformed in new[]{null,new string[0],new string[3],new[]{"avatar-contingency-pilot-2","operator","","clock"}})
                    Check.True(!ViveWozPhotonSession.ValidPilotPeerHello(malformed,true));
                var legacy=ViveWozPhotonSession.Settings("unused","asia");var pilot=ViveWozPhotonSession.PilotSettings("unused","asia");
                Check.Equal("avatar-woz-photon-3",legacy.AppVersion);Check.Equal("avatar-contingency-pilot-2",pilot.AppVersion);
                Check.Equal(Photon.Client.ConnectionProtocol.WebSocketSecure,pilot.Protocol);Check.True(!pilot.EnableProtocolFallback);
            });
            suite.Run("Pilot snapshot burst keeps only the newest validated waiting status",()=>{
                var inbox=new PilotSnapshotInbox(false);string error;
                Check.True(inbox.Take()==null);
                for(int i=0;i<512;i++)
                {
                    var status=new PilotPeerFrame{Sequence=i,SentAt=i,StateKey="waiting:"+i,Phase="Waiting"};
                    Check.True(inbox.Accept(PilotWozLink.Encode(status),1000+i,out error));
                }
                Check.Equal(511L,inbox.Superseded);
                var latest=inbox.Take();
                Check.Equal(511L,latest.Sequence);Check.Equal("waiting:511",latest.StateKey);
                Check.Near(1511,latest.ReceivedAt);Check.True(!latest.SharePose&&inbox.Take()==null);
            });
            suite.Run("Pilot snapshots ignore duplicates and older sequences without extending pose freshness",()=>{
                var inbox=new PilotSnapshotInbox(true);string error;
                var fresh=Frame();fresh.Sequence=3;
                var duplicate=PilotWozLink.Encode(fresh);var old=PilotWozLink.Encode(Frame());
                Check.True(inbox.Accept(duplicate,20,out error));
                Check.True(inbox.Accept(old,20.1,out error)&&inbox.Accept(duplicate,20.2,out error));
                var latest=inbox.Take();
                Check.Equal(3L,latest.Sequence);Check.Near(20,latest.ReceivedAt);
                Check.True(!PilotWozLink.PoseCurrent(latest,fresh.StateKey,20.31,.3));
                Check.True(inbox.Accept(duplicate,21,out error)&&inbox.Accept(old,22,out error));
                Check.True(inbox.Take()==null);
                fresh.Sequence++;
                Check.True(inbox.Accept(PilotWozLink.Encode(fresh),23,out error));
                Check.Equal(4L,inbox.Take().Sequence);Check.Equal(0L,inbox.Superseded);
            });
            suite.Run("Pilot snapshots replace an unconsumed pose with a nonsharing status and clear pending state",()=>{
                var inbox=new PilotSnapshotInbox(true);string error;
                var status=Frame();status.Sequence=2;status.SharePose=false;status.Condition="NoAvatar";
                Check.True(inbox.Accept(PilotWozLink.Encode(Frame()),20,out error));
                Check.True(inbox.Accept(PilotWozLink.Encode(status),20.01,out error));
                var hidden=inbox.Take();
                Check.True(!hidden.SharePose&&!hidden.HeadValid&&!hidden.EyeValid);
                Check.Equal("NoAvatar",hidden.Condition);Check.Near(0,hidden.Position.LengthSquared);
                Check.Equal(1L,inbox.Superseded);
                var next=Frame();next.Sequence=3;
                Check.True(inbox.Accept(PilotWozLink.Encode(next),21,out error));
                inbox.Clear();Check.True(inbox.Take()==null);
            });
            suite.Run("Pilot Ended snapshot cannot be displaced or revived by later Live poses",()=>{
                var inbox=new PilotSnapshotInbox(true);string error;
                var end=new PilotPeerFrame{StateKey="pilot-session:2:7",Sequence=2,Phase="Ended"};
                Check.True(inbox.Accept(PilotWozLink.Encode(Frame()),20,out error));
                Check.True(inbox.Accept(PilotWozLink.Encode(end),21,out error));
                var late=Frame();late.Sequence=3;
                Check.True(inbox.Accept(PilotWozLink.Encode(late),22,out error));
                var terminal=inbox.Take();
                Check.Equal("Ended",terminal.Phase);Check.True(!terminal.SharePose);
                Check.Equal(1L,inbox.Superseded);
                late.Sequence=4;Check.True(inbox.Accept(PilotWozLink.Encode(late),23,out error));
                Check.True(inbox.Take()==null);
            });
            suite.Run("Pilot snapshots validate all packets even when a newer sequence is pending",()=>{
                string error;
                foreach(var bytes in new[]{null,new byte[0],new byte[PilotWozLink.MaximumPacketBytes+1],
                    Raw(x:Double.NaN),Raw(share:2),Raw(echo:1,sequence:-1),Raw(echo:1)})
                {
                    var inbox=new PilotSnapshotInbox(true);var newer=Frame();newer.Sequence=5;
                    Check.True(inbox.Accept(PilotWozLink.Encode(newer),20,out error));
                    Check.True(!inbox.Accept(bytes,21,out error));
                    Check.Equal("invalid_pilot_packet",error);
                }
                var participant=new PilotSnapshotInbox(false);
                Check.True(participant.Accept(Raw(echo:1),20,out error));
                Check.Equal(0L,participant.Take().EchoSequence.Value);
            });
            suite.Run("Pilot snapshots reject nonfinite, negative and regressing receipt times",()=>{
                string error;var bytes=PilotWozLink.Encode(Frame());
                foreach(double receipt in new[]{Double.NaN,Double.NegativeInfinity,Double.PositiveInfinity,-1d})
                    Check.True(!new PilotSnapshotInbox(false).Accept(bytes,receipt,out error));
                var inbox=new PilotSnapshotInbox(false);
                Check.True(inbox.Accept(bytes,20,out error));inbox.Take();
                var next=Frame();next.Sequence=2;
                Check.True(!inbox.Accept(PilotWozLink.Encode(next),19.9,out error));
                Check.Equal("receipt_clock",error);
            });
            suite.Run("Pilot datagrams cannot leave or enter before peer confirmation completes",()=>{
                // An uninitialized test instance starts no Photon client/network.
                // Exercise the actual closed channel gates, without a public receipt injector.
                var session=(ViveWozPhotonSession)FormatterServices.GetUninitializedObject(typeof(ViveWozPhotonSession));
                typeof(ViveWozPhotonSession).GetField("thread",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(session,Thread.CurrentThread);
                typeof(ViveWozPhotonSession).GetField("pilot",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(session,true);
                Check.True(!session.PeerConfirmed&&!session.Complete);Check.True(!session.SendPilot(PilotWozLink.Encode(Frame())));
                Check.True(session.ReceivePilot()==null);
                Check.True(!session.ReadyForOffer&&!session.OfferAvailable);
            });
        }
    }
}
