using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace AvatarStroop.Core
{
    public enum PilotTask { InkColour, WordMeaning, SameDirection, OppositeDirection, VisualSearch }
    public enum PilotCondition { Live, Yoked, SustainedGaze, NoAvatar }
    internal enum PilotStimulusStream : uint { Tutorial=1, Exam=2, Original=3, Replacement=4 }
    // Values match the existing physical VIVE quadrants (red/up, green/right,
    // blue/down, yellow/left). Colour is only an input code in direction tasks.
    public enum PilotDirection { Up, Right, Down, Left }
    public enum PilotPhase { Setup, Tutorial, TutorialFeedback, ExamReady, Countdown, Exam, ExamResult,
        BlockReady, Formal, Celebration, Questionnaire, Rest, TaskComplete, Ended }

    public sealed class PilotConfiguration
    {
        public const string PresentationVersion="seminar-room-3-wall-metaperson-5";
        public const string TrackingFrame="seminar-close-pair-v1";
        public const string OperatorPromptPolicy="formal_live_only";
        public const string Version="contingency-pilot-v1";
        public const string AllocationVersion="contingency-williams-v1";
        public const string StimulusVersion="contingency-stimuli-v2";
        public string ParticipantId {get;private set;}
        public string SessionId {get;private set;}
        public int EnrollmentSlot {get;private set;}
        public uint Seed {get;private set;}
        public double BlockSeconds {get;private set;}
        public double MinimumRestSeconds {get;private set;}
        public double CountdownSeconds {get{return 5;}}
        public bool ShowHints {get;private set;}
        public bool ShowPadColours {get;private set;}
        public double LiveEyeLossSeconds {get;private set;}
        public double EyeRecoverySeconds {get;private set;}
        public bool SourceLibraryOnly {get;private set;}
        public bool AllowReplacement {get;private set;}
        public IReadOnlyList<PilotTask> Tasks {get;private set;}
        public PilotConfiguration(string participantId,int enrollmentSlot,IEnumerable<PilotTask> selectedTasks,
            uint seed=20261207,double blockSeconds=120,double minimumRestSeconds=30,
            bool showHints=true,bool showPadColours=true,string sessionId=null,
            double liveEyeLossSeconds=1,double eyeRecoverySeconds=3,bool sourceLibraryOnly=false,bool allowReplacement=true)
        {
            ParticipantAssignment assignment;
            if(!ParticipantAssignment.TryCreate(participantId,TaskKind.Stroop,ResponseRule.InkColor,out assignment))
                throw new ArgumentException("Use an anonymous participant code P001 through P999.");
            if(enrollmentSlot<0||enrollmentSlot>999999)throw new ArgumentOutOfRangeException("enrollmentSlot");
            if(!Finite(blockSeconds)||blockSeconds<1||blockSeconds>3600||!Finite(minimumRestSeconds)||minimumRestSeconds<30||minimumRestSeconds>3600)
                throw new ArgumentOutOfRangeException("duration");
            if(!Finite(liveEyeLossSeconds)||liveEyeLossSeconds<=0||liveEyeLossSeconds>60||!Finite(eyeRecoverySeconds)||eyeRecoverySeconds<=0||eyeRecoverySeconds>60)
                throw new ArgumentOutOfRangeException("eye policy");
            var tasks=new List<PilotTask>();
            foreach(var task in selectedTasks??throw new ArgumentNullException("selectedTasks"))
            {if(!Enum.IsDefined(typeof(PilotTask),task)||tasks.Contains(task))throw new ArgumentException("Select unique supported tasks.");tasks.Add(task);}
            if(tasks.Count==0)throw new ArgumentException("Select at least one task.");
            tasks.Sort();
            // Williams order for the selected task set, with reversed rows for
            // odd counts. Enrollment slots are frozen, never compacted after loss.
            var order=new List<PilotTask>();int n=tasks.Count,row=enrollmentSlot%n;
            for(int i=0;i<n;i++)
            {int offset=i==0?0:(i%2==1?(i+1)/2:n-i/2);order.Add(tasks[(offset+row)%n]);}
            if(n%2==1&&(enrollmentSlot/n)%2==1)order.Reverse();
            ParticipantId=assignment.ParticipantId;EnrollmentSlot=enrollmentSlot;Seed=seed;BlockSeconds=blockSeconds;
            MinimumRestSeconds=minimumRestSeconds;ShowHints=showHints;ShowPadColours=showPadColours;
            LiveEyeLossSeconds=liveEyeLossSeconds;EyeRecoverySeconds=eyeRecoverySeconds;
            SourceLibraryOnly=sourceLibraryOnly;AllowReplacement=allowReplacement;
            SessionId=sessionId??("pilot-"+Guid.NewGuid().ToString("N"));
            if(String.IsNullOrWhiteSpace(SessionId)||SessionId.Length>100||SessionId.IndexOfAny(new[]{'\r','\n',',','/','\\'})>=0)
                throw new ArgumentException("Invalid session identity.");
            Tasks=new ReadOnlyCollection<PilotTask>(order);
        }
        internal static bool Finite(double value){return !Double.IsNaN(value)&&!Double.IsInfinity(value);}
        internal Allocation Allocation(PilotTask task)
        {return TrialPlans.ParticipantAllocation(AllocationVersion+"-"+ParticipantId+"-"+task,EnrollmentSlot,(int)task);}
        public PilotCondition[] Conditions(PilotTask task)
        {return SourceLibraryOnly?new[]{PilotCondition.Live}:Array.ConvertAll(Allocation(task).Order,c=>(PilotCondition)(int)c);}
        public int[] ListIndices(PilotTask task)
        {var allocation=Allocation(task);return SourceLibraryOnly?new[]{allocation.ListByBlock[Array.IndexOf(allocation.Order,Condition.A)]}:allocation.ListByBlock;}

        // Mix each dimension before adding the next. Linear task/chunk offsets
        // used to cancel the list offsets inside the colour and search generators.
        // Do not key these streams on block position, condition, ID or performance.
        internal static uint Substream(uint seed,uint key)
        {
            unchecked
            {
                uint value=seed^(key+0x9E3779B9u);
                value=(value^(value>>16))*0x85EBCA6Bu;
                value=(value^(value>>13))*0xC2B2AE35u;
                return value^(value>>16);
            }
        }
        public uint TaskSeed(PilotTask task){return Substream(Seed,(uint)task);}
        internal uint StimulusSeed(PilotTask task,PilotStimulusStream stream,int roundOrChunk)
        {return Substream(Substream(TaskSeed(task),(uint)stream),(uint)roundOrChunk);}
    }

    public sealed class PilotTrial
    {
        public string Id {get;internal set;}
        public int Index {get;internal set;}
        public string LearningStage {get;internal set;}
        public Stimulus Stimulus {get;internal set;}
        public PilotDirection? Direction {get;internal set;}
        public Colour? ExpectedPad {get;internal set;}
        public string ExpectedAnswer {get;internal set;}
        public double? Onset {get;internal set;}
        public double? ResponseTime {get;internal set;}
        public bool? Correct {get;internal set;}
        public string Response {get;internal set;}
        public string Outcome {get;internal set;}
        public double? ReactionSeconds {get{return Onset.HasValue&&ResponseTime.HasValue?ResponseTime-Onset:null;}}
        public bool IsVisualSearch {get{return Stimulus!=null&&Stimulus.IsVisualSearch;}}
        internal double PreviewEnds;
    }

    public sealed class PilotEvent
    {
        public long Sequence {get;private set;}
        public double Time {get;private set;}
        public string Kind {get;private set;}
        public IReadOnlyDictionary<string,string> Fields {get;private set;}
        internal PilotEvent(long sequence,double time,string kind,Dictionary<string,string> fields)
        {Sequence=sequence;Time=time;Kind=kind;Fields=new ReadOnlyDictionary<string,string>(fields);}
    }

    public static class PilotQuestionnaire
    {
        public const string Version="contingency-custom-six-pilot-v1";
        public const int Count=6;
        static readonly string[] ids={"watched","evaluated","negative_evaluation_worry","contingency","social_presence","mental_effort"};
        static readonly string[] text={
            "During this block, I felt watched while completing the task.",
            "During this block, I felt that my task performance was being evaluated.",
            "During this block, I worried about receiving a negative judgment of my task performance.",
            "During this block, the observer's attention seemed to respond to what I was doing.",
            "During this block, I felt that another person was present with me.",
            "During this block, completing the task required a lot of mental effort."
        };
        public static string Id(int index){Validate(index);return ids[index];}
        public static string Item(int index){Validate(index);return text[index];}
        static void Validate(int index){if(index<0||index>=Count)throw new ArgumentOutOfRangeException("index");}
    }
}
