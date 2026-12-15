using System;
using System.Globalization;
using System.IO;
using System.Text;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // The shared room/role/confirmation implementation is ViveWozPhotonSession.
    // Only formal Live requests may carry a prompt. No answers, accuracy or RT fields.
    public sealed class PilotPeerFrame
    {
        public long Sequence;
        public double SentAt,ReceivedAt;
        public string StateKey="",Task="",Phase="",Condition="";
        public bool SharePose,HeadValid,EyeValid;
        // Operator reports headset readiness. Only the participant owns the
        // formal countdown. Neither field requires a pose in non-Live blocks.
        public bool OperatorReady;
        public byte CountdownSeconds;
        // Participant clock/status only, with no trial count, score or response.
        public ushort BlockSecondsRemaining;
        public bool InterruptedRest;
        // Participant equipment only. No free text, button values or answers.
        public PilotReadiness ParticipantReadiness;
        public bool ParticipantLinkDelayed;
        public PilotPrompt Prompt;
        // Local presentation only. A held sample cannot be sent as new input.
        public bool NetworkHeld { get; private set; }
        internal PilotPeerFrame HoldHead()
        {
            var copy = (PilotPeerFrame)MemberwiseClone();
            copy.NetworkHeld = true;
            copy.Prompt = null;
            copy.BlockSecondsRemaining = 0;
            copy.InterruptedRest = false;
            copy.EyeValid = copy.OperatorReady = false;
            copy.EyeDirection = new Vec3();
            copy.EchoSequence = null;
            copy.EchoSentAt = copy.ApplicationRoundTripSeconds = null;
            return copy;
        }
        public Vec3 Position,EyeDirection;
        public Rotation HeadRotation;
        public long? EchoSequence {get;internal set;}
        public double? EchoSentAt {get;internal set;}
        // Computed only on the participant. Includes queuing and operator poll
        // time. It says nothing about display or human gaze response latency.
        public double? ApplicationRoundTripSeconds {get;internal set;}
    }

    internal sealed class PilotPoseEcho
    {
        // Keep bounded send receipts, never a second copy of the pose stream.
        struct Stamp {internal long Sequence;internal double SentAt;}
        readonly Stamp[] sent=new Stamp[128];
        string stateKey,phase;
        long firstSequence;

        internal static void Prepare(PilotPeerFrame outgoing,PilotPeerFrame participant)
        {
            Clear(outgoing);
            if(!outgoing.SharePose||!outgoing.HeadValid||outgoing.Condition!="Live"||
                !PilotWozLink.PoseCurrent(participant,outgoing.StateKey,outgoing.SentAt,PilotWozLink.DelayedPoseSeconds)||
                participant.Phase!=outgoing.Phase||!String.IsNullOrEmpty(outgoing.Task)&&participant.Task!=outgoing.Task)return;
            outgoing.EchoSequence=participant.Sequence;
            outgoing.EchoSentAt=participant.SentAt;
        }
        static void Clear(PilotPeerFrame frame)
        {frame.EchoSequence=null;frame.EchoSentAt=null;frame.ApplicationRoundTripSeconds=null;}

        internal void Sent(PilotPeerFrame frame)
        {
            if(!frame.SharePose||!frame.HeadValid){stateKey=null;return;}
            if(stateKey!=frame.StateKey||phase!=frame.Phase)
            {
                stateKey=frame.StateKey;phase=frame.Phase;firstSequence=frame.Sequence;
            }
            sent[frame.Sequence%sent.Length]=new Stamp{Sequence=frame.Sequence,SentAt=frame.SentAt};
        }
        internal void Match(PilotPeerFrame reply)
        {
            // A packet in flight can arrive after a phase transition. Keep the
            // existing pose gates independent of this optional measurement.
            if(reply.EchoSequence.HasValue&&reply.StateKey==stateKey&&reply.Phase==phase&&
                reply.EchoSequence.Value>=firstSequence)
            {
                var stamp=sent[reply.EchoSequence.Value%sent.Length];
                if(stamp.Sequence==reply.EchoSequence.Value&&stamp.SentAt==reply.EchoSentAt&&
                    reply.ReceivedAt>=stamp.SentAt&&!Double.IsInfinity(reply.ReceivedAt))
                {
                    reply.ApplicationRoundTripSeconds=reply.ReceivedAt-stamp.SentAt;
                    return;
                }
            }
            Clear(reply);
        }
        internal double? CurrentRoundTrip(PilotPeerFrame reply,double now)
        {
            return PilotWozLink.PoseCurrent(reply,stateKey,now,PilotWozLink.DelayedPoseSeconds)&&
                reply.Phase==phase&&reply.EchoSequence>=firstSequence ? reply.ApplicationRoundTripSeconds : null;
        }
    }

    // Measure snapshots available to the application, after coalescing. Never
    // bridge a break in sharing, a new block/attempt or a phase boundary.
    internal sealed class PilotLiveGaps
    {
        internal double? LastSeconds {get;private set;}
        internal double? MaxSeconds {get;private set;}
        internal long OverWarning {get;private set;}
        internal long OverLimit {get;private set;}

        internal void Observe(PilotPeerFrame previous,PilotPeerFrame current)
        {
            if(previous==null||current==null||previous.Sequence>=current.Sequence||
                previous.ReceivedAt>current.ReceivedAt||previous.Phase!=current.Phase||previous.Task!=current.Task||
                !PilotWozLink.PoseCurrent(previous,previous.StateKey,previous.ReceivedAt,PilotWozLink.DelayedPoseSeconds)||
                !PilotWozLink.PoseCurrent(current,previous.StateKey,current.ReceivedAt,PilotWozLink.DelayedPoseSeconds))return;
            double gap=current.ReceivedAt-previous.ReceivedAt;
            LastSeconds=gap;
            MaxSeconds=Math.Max(MaxSeconds??0,gap);
            if(current.ReceivedAt>previous.ReceivedAt+PilotWozLink.WarningPoseAgeSeconds)OverWarning++;
            if(current.ReceivedAt>previous.ReceivedAt+PilotWozLink.DelayedPoseSeconds)OverLimit++;
        }
    }
    // Each pilot datagram is a complete snapshot, not a state transition or
    // a delta. Photon can invoke many callbacks within a single Service call.
    // Validate every packet while it is owned by Photon, keeping only the
    // newest decoded snapshot. Setup commands use a separate, ordered path.
    internal sealed class PilotSnapshotInbox
    {
        readonly bool isOperator;
        PilotPeerFrame pending;
        long highest=-1;
        double lastReceipt=-1;
        bool ended;
        internal long Superseded {get;private set;}

        internal PilotSnapshotInbox(bool isOperator){this.isOperator=isOperator;}
        internal bool Accept(byte[] bytes,double receipt,out string error)
        {
            error=null;
            if(!WireCodec.Finite(receipt)||receipt<0||receipt<lastReceipt)
            {error="receipt_clock";return false;}
            PilotPeerFrame frame;
            if(bytes==null||!PilotWozLink.TryDecode(bytes,bytes.Length,out frame)||
                (isOperator ? frame.EchoSequence.HasValue||frame.OperatorReady :
                    frame.Prompt!=null||frame.CountdownSeconds!=0||frame.BlockSecondsRemaining!=0||frame.InterruptedRest||
                    frame.ParticipantReadiness!=PilotReadiness.Unknown||frame.ParticipantLinkDelayed))
            {error="invalid_pilot_packet";return false;}
            lastReceipt=receipt;
            if(ended||frame.Sequence<=highest)return true;
            highest=frame.Sequence;
            frame.ReceivedAt=receipt;
            if(pending!=null)Superseded++;
            pending=frame;
            ended=frame.Phase==nameof(PilotPhase.Ended);
            return true;
        }
        internal PilotPeerFrame Take()
        {
            var result=pending;
            pending=null;
            return result;
        }
        internal void Clear(){pending=null;}
    }

    public sealed class PilotWozLink : IDisposable
    {
        const int Magic=0x36545043;
        internal const int MaximumPacketBytes=4096;
        // Local time since receipt, not RTT. These classify signal quality.
        // A delayed signal cannot confirm readiness or supply measured gaze.
        // It never terminates an ongoing block or resets its clock.
        internal const double WarningPoseAgeSeconds=.3;
        internal const double DelayedPoseSeconds=.5;
        static readonly Encoding StrictUtf8=new UTF8Encoding(false,true);
        readonly MonotonicClock clock;
        readonly PilotPoseEcho participantSends;
        readonly PilotLiveGaps liveGaps=new PilotLiveGaps();
        long sequence;
        double lastService=-1;
        public double LongestServiceGap {get;private set;}
        public long Superseded => Room.PilotSuperseded;
        public ViveWozPhotonSession Room {get;private set;}
        public PilotPeerFrame Latest {get;private set;}
        public string Failure {get;private set;}
        public bool IsOperator {get;private set;}
        public bool Connected {get{return Failure==null&&Room.Complete;}}
        public string Transport => Room.PilotTransport;
        public long? ServerRoundTripMilliseconds => Room.RoomReady&&Room.RoundTripMilliseconds>0 ? (long?)Room.RoundTripMilliseconds : null;
        public double? ApplicationRoundTripSeconds => Connected&&!IsOperator ? participantSends.CurrentRoundTrip(Latest,clock.Now) : null;
        public double? LastLiveGapSeconds => liveGaps.LastSeconds;
        public double? MaxLiveGapSeconds => liveGaps.MaxSeconds;
        public long LiveGapCountOverWarning => liveGaps.OverWarning;
        public long LiveGapCountOverLimit => liveGaps.OverLimit;
        static string Milliseconds(double? seconds)
        {return seconds.HasValue?(seconds.Value*1000).ToString("0.#",CultureInfo.InvariantCulture)+" ms":"--";}
        public string NetworkSummary => (Transport??"--")+"  /  Server RTT "+Milliseconds(ServerRoundTripMilliseconds/1000.0)+
            (IsOperator?"":"  /  Echo RTT "+Milliseconds(ApplicationRoundTripSeconds))+
            "\nLive gap "+Milliseconds(LastLiveGapSeconds)+"  /  Peak "+Milliseconds(MaxLiveGapSeconds)+
            "  /  Over "+Milliseconds(WarningPoseAgeSeconds)+"  "+LiveGapCountOverWarning+
            "  /  Over "+Milliseconds(DelayedPoseSeconds)+"  "+LiveGapCountOverLimit;
        public PilotWozLink(string appId,string region,MonotonicClock clock,bool isOperator,string room=null)
        {
            this.clock=clock??throw new ArgumentNullException("clock");IsOperator=isOperator;
            if(!isOperator)participantSends=new PilotPoseEcho();
            Room=isOperator?ViveWozPhotonSession.CreatePilotOperator(appId,region,clock):
                ViveWozPhotonSession.JoinPilotParticipant(appId,region,clock,room);
        }
        public void Service()
        {
            double started=clock.Now;
            double gap=lastService<0?0:started-lastService;
            lastService=started;
            if(Connected)LongestServiceGap=Math.Max(LongestServiceGap,gap);
            Room.Service();if(Room.Terminal){Failure=Room.FailureReason;Latest=null;return;}
            if(!Connected)return;
            var frame=Room.ReceivePilot();
            if(frame==null)return;
            // A stalled dispatcher may deliver old poses with new callback
            // timestamps. Wait for a new poll before trusting pose again.
            if((frame.SharePose || frame.OperatorReady || frame.CountdownSeconds!=0 ||
                frame.ParticipantReadiness!=PilotReadiness.Unknown) && gap>DelayedPoseSeconds)
            {
                Latest=null;
                return;
            }
            if(!IsOperator)participantSends.Match(frame);
            liveGaps.Observe(Latest,frame);
            Latest=frame;
        }
        public bool Send(PilotPeerFrame frame)
        {
            if(!Connected||frame==null||IsOperator&&frame.Prompt!=null)return false;
            frame.Sequence=sequence++;frame.SentAt=clock.Now;
            PilotPoseEcho.Prepare(frame,IsOperator?Latest:null);
            if(!Room.SendPilot(Encode(frame)))return false;
            if(!IsOperator)participantSends.Sent(frame);
            return true;
        }
        public bool TryPose(string stateKey,double maximumAge,out PilotPeerFrame frame)
        {
            frame=Latest;
            return Connected&&PoseCurrent(frame,stateKey,clock.Now,maximumAge);
        }
        internal static bool PoseCurrent(PilotPeerFrame frame,string stateKey,double now,double maximumAge)
        {return frame!=null&&Finite(now)&&Finite(maximumAge)&&maximumAge>0&&!frame.NetworkHeld&&
            !String.IsNullOrEmpty(stateKey)&&frame.SharePose&&frame.HeadValid&&frame.StateKey==stateKey&&
            frame.Condition=="Live"&&SharingPhase(frame.Phase)&&Finite(frame.ReceivedAt)&&frame.ReceivedAt>=0&&
            now>=frame.ReceivedAt&&now<=frame.ReceivedAt+maximumAge;}
        internal static byte[] Encode(PilotPeerFrame f)
        {
            if(f==null||!HeaderValid(f)||!EchoValid(f))throw new ArgumentException("Invalid pilot pose header.");
            if(f.SharePose&&(f.HeadValid&&(!f.HeadRotation.IsUnit||!PositionValid(f.Position))||f.EyeValid&&(!f.HeadValid||!f.EyeDirection.IsUnit)))
                throw new ArgumentException("Invalid reported head or gaze pose.");
            using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms,StrictUtf8))
            {
                w.Write(Magic);w.Write(f.Sequence);w.Write(f.SentAt);
                w.Write(f.StateKey??"");w.Write(f.Task??"");w.Write(f.Phase??"");w.Write(f.Condition??"");
                w.Write(f.SharePose);w.Write(f.SharePose&&f.HeadValid);w.Write(f.SharePose&&f.EyeValid);
                w.Write(f.OperatorReady);w.Write(f.CountdownSeconds);
                w.Write(f.BlockSecondsRemaining);w.Write(f.InterruptedRest);
                w.Write((byte)f.ParticipantReadiness);w.Write(f.ParticipantLinkDelayed);
                PilotPrompt.Write(w,f.Prompt);
                if(f.SharePose)
                {
                    // Invalid values are explicit flags, never stale measurements.
                    Vector(w,f.HeadValid?f.Position:new Vec3());var q=f.HeadValid?f.HeadRotation:Rotation.Identity;
                    w.Write(q.X);w.Write(q.Y);w.Write(q.Z);w.Write(q.W);Vector(w,f.EyeValid?f.EyeDirection:new Vec3());
                    w.Write(f.EchoSequence.HasValue);
                    if(f.EchoSequence.HasValue){w.Write(f.EchoSequence.Value);w.Write(f.EchoSentAt.Value);}
                }
                return ms.ToArray();
            }
        }
        internal static bool TryDecode(byte[] bytes,int length,out PilotPeerFrame f)
        {
            f=null;
            try
            {
                if(bytes==null||length<27||length>MaximumPacketBytes||length>bytes.Length)return false;
                using(var ms=new MemoryStream(bytes,0,length,false))using(var r=new BinaryReader(ms,StrictUtf8))
                {
                    if(r.ReadInt32()!=Magic)return false;
                    var p=new PilotPeerFrame{Sequence=r.ReadInt64(),SentAt=r.ReadDouble(),StateKey=ReadText(r,200),Task=ReadText(r,40),Phase=ReadText(r,40),Condition=ReadText(r,40),
                        SharePose=ReadBool(r),HeadValid=ReadBool(r),EyeValid=ReadBool(r),
                        OperatorReady=ReadBool(r),CountdownSeconds=r.ReadByte(),
                        BlockSecondsRemaining=r.ReadUInt16(),InterruptedRest=ReadBool(r),
                        ParticipantReadiness=(PilotReadiness)r.ReadByte(),ParticipantLinkDelayed=ReadBool(r),Prompt=PilotPrompt.Read(r)};
                    if(!HeaderValid(p))return false;
                    if(p.SharePose)
                    {
                        p.Position=Vector(r);p.HeadRotation=new Rotation(r.ReadDouble(),r.ReadDouble(),r.ReadDouble(),r.ReadDouble());p.EyeDirection=Vector(r);
                        if(ReadBool(r)){p.EchoSequence=r.ReadInt64();p.EchoSentAt=r.ReadDouble();}
                    }
                    if(ms.Position!=ms.Length||p.Prompt!=null&&p.EchoSequence.HasValue||!EchoValid(p)||!p.SharePose&&(p.HeadValid||p.EyeValid)||p.EyeValid&&!p.HeadValid||
                        p.SharePose&&(!PositionValid(p.Position)||!p.HeadRotation.IsUnit||!VectorFinite(p.EyeDirection))||p.EyeValid&&!p.EyeDirection.IsUnit)return false;
                    f=p;return true;
                }
            }
            catch(Exception){return false;}
        }
        static bool EchoValid(PilotPeerFrame f)
        {
            if(!f.EchoSequence.HasValue)return !f.EchoSentAt.HasValue;
            return f.SharePose&&f.HeadValid&&f.EchoSequence.Value>=0&&f.EchoSentAt.HasValue&&
                Finite(f.EchoSentAt.Value)&&f.EchoSentAt.Value>=0;
        }
        static bool HeaderValid(PilotPeerFrame f)
        {
            if(f.NetworkHeld||!PilotReadinessRules.ValidPacket(f)||f.Prompt!=null&&!f.Prompt.Matches(f))return false;
            if(f.Sequence<0||!Finite(f.SentAt)||f.SentAt<0||!StateKey(f.StateKey)||
                !EnumName<PilotTask>(f.Task,true)||!EnumName<PilotCondition>(f.Condition,true)||
                !(f.Phase=="Waiting"||EnumName<PilotPhase>(f.Phase,false)))return false;
            if(f.OperatorReady&&(String.IsNullOrEmpty(f.Condition)||(f.Phase!="BlockReady"&&f.Phase!="Countdown")||
                (f.Condition=="Live"&&(!f.SharePose||!f.HeadValid))))return false;
            if(f.CountdownSeconds!=0&&(f.OperatorReady||f.CountdownSeconds>5||f.Phase!="Countdown"||
                String.IsNullOrEmpty(f.Condition)))return false;
            if(f.BlockSecondsRemaining!=0&&(f.BlockSecondsRemaining>3600||f.Phase!="Formal"||
                String.IsNullOrEmpty(f.Condition)||f.EchoSequence.HasValue))return false;
            if(f.InterruptedRest&&f.Phase!="Rest")return false;
            return !f.SharePose||f.Condition=="Live"&&SharingPhase(f.Phase);
        }
        static bool EnumName<T>(string value,bool allowEmpty) where T:struct
        {T parsed;return allowEmpty&&String.IsNullOrEmpty(value)||value!=null&&Enum.TryParse<T>(value,out parsed)&&Enum.IsDefined(typeof(T),parsed)&&parsed.ToString()==value;}
        static bool SharingPhase(string value){return value=="BlockReady"||value=="Countdown"||value=="Formal";}
        static bool StateKey(string value)
        {
            if(String.IsNullOrEmpty(value)||value.Length>200)return false;
            foreach(char c in value)if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_'||c==':'))return false;
            return true;
        }
        static bool PositionValid(Vec3 v){return VectorFinite(v)&&Math.Abs(v.X)<=1000&&Math.Abs(v.Y)<=1000&&Math.Abs(v.Z)<=1000;}
        static bool ReadBool(BinaryReader r){byte value=r.ReadByte();if(value>1)throw new InvalidDataException("Invalid Boolean.");return value==1;}
        static string ReadText(BinaryReader r,int maximumBytes)
        {
            // Read the same 7-bit prefix BinaryWriter uses, checking the byte
            // bound before allocation/UTF8 decode rather than after ReadString.
            int length=0,shift=0;byte part;
            do
            {
                if(shift>=28)throw new InvalidDataException("Invalid string size.");
                part=r.ReadByte();length|=(part&127)<<shift;shift+=7;
            }while((part&128)!=0);
            if(length>maximumBytes||length>r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException("Oversize pilot string.");
            var bytes=r.ReadBytes(length);return StrictUtf8.GetString(bytes);
        }
        static bool Finite(double d){return !Double.IsNaN(d)&&!Double.IsInfinity(d);}
        static bool VectorFinite(Vec3 v){return Finite(v.X)&&Finite(v.Y)&&Finite(v.Z);}
        static void Vector(BinaryWriter w,Vec3 v){w.Write(v.X);w.Write(v.Y);w.Write(v.Z);}
        static Vec3 Vector(BinaryReader r){return new Vec3(r.ReadDouble(),r.ReadDouble(),r.ReadDouble());}
        public void Dispose(){Latest=null;Room.Dispose();}
    }
}
