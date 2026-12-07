using System;
using System.Collections.Generic;
using System.Globalization;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Adapts the existing native acquisition queue. It never re-polls the SDK,
    // invents head poses for earlier callbacks, or turns render frames into native samples.
    public sealed class PilotEyeCapture : IDisposable
    {
        readonly ViveProEyeWorker worker;
        readonly PilotSessionRecorder recorder;
        readonly ViveRawRevocation authority=new ViveRawRevocation();
        object run;
        double boundary;
        double lastDrain;
        bool stopped;
        public string CaptureId {get;private set;}="capture-"+Guid.NewGuid().ToString("N");
        public long NativeRecords {get;private set;}
        public string CurrentIssue {get;private set;}
        public bool Started {get{return run!=null&&!stopped;}}
        public PilotEyeCapture(ViveProEyeWorker worker,PilotSessionRecorder recorder)
        {this.worker=worker??throw new ArgumentNullException("worker");this.recorder=recorder??throw new ArgumentNullException("recorder");}
        public bool TryStart(double formalBoundary)
        {
            if(stopped)return false;if(run!=null)return true;
            if(Double.IsNaN(formalBoundary)||Double.IsInfinity(formalBoundary)||formalBoundary<0)throw new ArgumentOutOfRangeException("formalBoundary");
            if(!worker.TryEnableStatusEvidence(256,authority,out run,true))
            {CurrentIssue="Waiting for the current eye worker before recording native acquisition.";return false;}
            boundary=formalBoundary;CurrentIssue=null;return true;
        }
        public int Drain(double now,IDictionary<string,string> formalContext,int maxSamples=256)
        {
            if(maxSamples<1||maxSamples>2048)throw new ArgumentOutOfRangeException("maxSamples");
            if(!Started||!authority.MayReserve)return 0;
            lastDrain=now;
            string stage;if(formalContext==null||!formalContext.TryGetValue("learning_stage",out stage)||stage!="formal")
                throw new InvalidOperationException("Stop native capture before returning to training.");
            int count=0;
            for(int i=0;i<maxSamples;i++)
            {
                ViveRawEyeAcquisition sample;var disposition=worker.TryDequeueAcquisition(run,out sample);
                if(disposition==ViveProEyeWorker.StatusDisposition.Empty||disposition==ViveProEyeWorker.StatusDisposition.Busy)break;
                if(disposition!=ViveProEyeWorker.StatusDisposition.Event)
                {CurrentIssue="Native acquisition unavailable: "+disposition;break;}
                if(sample.Poll==null||sample.Poll.Eye==null){CurrentIssue="Native acquisition has no eye payload.";Stop();break;}
                if(sample.Poll.Eye.ObservedLocalSeconds<boundary)continue;
                var fields=NativeFields(sample);
                fields["capture_id"]=CaptureId;
                fields["learning_stage"]="formal";fields["context_basis"]="native_time_unaligned_use_task_timeline";
                fields["drained_at_seconds"]=Number(now);
                // The current task label is explicitly drain-time context, not historical attribution.
                foreach(var context in formalContext)fields["drain_"+context.Key]=context.Value;
                if(!recorder.RecordObservation(sample.Poll.Eye.ObservedLocalSeconds,"eye_acquisition",fields))
                {CurrentIssue="Native acquisition could not be queued: "+recorder.Failure;Stop();break;}
                count++;NativeRecords++;
            }
            for(int i=0;i<32&&Started;i++)
            {
                var result=worker.TryRecordPilotStatus(run,authority,recorder,CaptureId);
                if(result==ViveProEyeWorker.StatusDisposition.Empty||result==ViveProEyeWorker.StatusDisposition.Busy)break;
                if(result!=ViveProEyeWorker.StatusDisposition.Event){CurrentIssue="Eye status queue unavailable: "+result;break;}
            }
            return count;
        }
        public void Stop()
        {
            if(stopped)return;stopped=true;authority.Revoke();if(run!=null)worker.TryStopStatusEvidence(run);
            if(run!=null)recorder.RecordObservation(Math.Max(boundary,lastDrain),"eye_capture_stopped",new Dictionary<string,string>{
                {"capture_id",CaptureId},{"native_records",NativeRecords.ToString(CultureInfo.InvariantCulture)},{"last_drain_seconds",Number(lastDrain)},
                {"boundary_seconds",Number(boundary)},{"tail_coverage","UNVERIFIED_IMMEDIATE_STOP_NO_NATIVE_SEAL"}});
        }
        public void Dispose(){Stop();}
        internal static string Number(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
        internal static Dictionary<string,string> NativeFields(ViveRawEyeAcquisition value)
        {
            var poll=value.Poll;var eye=poll.Eye;
            var fields=new Dictionary<string,string>{{"acquisition_sequence",value.Sequence.ToString(CultureInfo.InvariantCulture)},
                {"worker_published_seconds",Number(value.WorkerPublishedLocalSeconds)},{"native_frame",eye.FrameSequence.ToString(CultureInfo.InvariantCulture)},
                {"native_timestamp",eye.Timestamp.ToString(CultureInfo.InvariantCulture)},{"eye_observed_seconds",Number(eye.ObservedLocalSeconds)},
                {"native_timestamp_basis","opaque_vendor_timestamp_not_synchronized"},{"runtime",poll.Runtime.ToString()},{"calibration",poll.Calibration.ToString()},
                {"device_connected",poll.EyeDeviceConnected.ToString()},{"no_eye_data",eye.NoUser.ToString()},
                {"native_result",poll.NativeResultCode.HasValue?poll.NativeResultCode.Value.ToString(CultureInfo.InvariantCulture):null},
                {"eligible_polls",value.EligiblePolls.ToString(CultureInfo.InvariantCulture)},{"duplicate_polls",value.DuplicatePolls.ToString(CultureInfo.InvariantCulture)},
                {"native_sequence_gaps",value.NativeSequenceGapCount.ToString(CultureInfo.InvariantCulture)},
                {"native_sequence_discontinuities",value.NativeSequenceDiscontinuities.ToString(CultureInfo.InvariantCulture)}};
            AddRay(fields,"left",eye.Left);AddRay(fields,"right",eye.Right);AddRay(fields,"combined",eye.Combined);
            var d=poll.NativeDiagnostics;
            if(d!=null)
            {
                fields["capture_mode"]=d.CaptureMode;fields["poll_started_seconds"]=Number(d.PollStartedLocalSeconds);fields["poll_returned_seconds"]=Number(d.PollReturnedLocalSeconds);
                if(d.CallbackObservedLocalSeconds.HasValue)fields["callback_observed_seconds"]=Number(d.CallbackObservedLocalSeconds.Value);
                if(d.CalibrationNeeded.HasValue)fields["calibration_needed"]=d.CalibrationNeeded.Value.ToString();
                if(d.CalibrationReturnedLocalSeconds.HasValue)fields["calibration_queried_seconds"]=Number(d.CalibrationReturnedLocalSeconds.Value);
            }
            return fields;
        }
        static void AddRay(IDictionary<string,string> fields,string prefix,ViveEyeRay ray)
        {
            fields[prefix+"_present"]=(ray!=null).ToString();if(ray==null)return;
            fields[prefix+"_validity_mask"]=ray.ValidityMask.ToString(CultureInfo.InvariantCulture);
            fields[prefix+"_origin_valid"]=ray.OriginReportedValid.ToString();fields[prefix+"_direction_valid"]=ray.DirectionReportedValid.ToString();
            fields[prefix+"_origin_mm_x"]=Number(ray.OriginMillimeters.X);fields[prefix+"_origin_mm_y"]=Number(ray.OriginMillimeters.Y);fields[prefix+"_origin_mm_z"]=Number(ray.OriginMillimeters.Z);
            fields[prefix+"_direction_x"]=Number(ray.Direction.X);fields[prefix+"_direction_y"]=Number(ray.Direction.Y);fields[prefix+"_direction_z"]=Number(ray.Direction.Z);
        }
    }
}
