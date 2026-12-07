using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace AvatarStroop.Runtime
{
    public sealed partial class ViveProEyeWorker
    {
        // Pilot CSV has its own explicit sink. Preserve the installed raw-journal
        // proof boundary: this method never grants a legacy admission receipt.
        // A status FIFO item is consumed only after this exact recorder accepted it.
        internal StatusDisposition TryRecordPilotStatus(object runIdentity,ViveRawRevocation authority,PilotSessionRecorder recorder,string captureId)
        {
            if(!Object.ReferenceEquals(Thread.CurrentThread,headThread)||runIdentity==null||authority==null||recorder==null)return StatusDisposition.Unavailable;
            if(!Monitor.TryEnter(gate))return StatusDisposition.Busy;
            try
            {
                if(disposed||current==null||!Object.ReferenceEquals(current,runIdentity)||!Object.ReferenceEquals(current.StatusAuthority,authority)||
                    !authority.MayReserve||!current.StatusEnabled||current.StopRequested||!GenerationLive(current)||Volatile.Read(ref statusRevoked)!=0)return StatusDisposition.Unavailable;
                if(current.StatusFault)return StatusDisposition.Faulted;
                if(current.StatusReserved!=null)return StatusDisposition.Reserved;
                if(current.StatusCount==0)return StatusDisposition.Empty;
                var value=current.StatusQueue[current.StatusHead];if(value==null)return StatusDisposition.Faulted;
                var fields=new Dictionary<string,string>{{"status_sequence",value.Sequence.ToString(CultureInfo.InvariantCulture)},
                    {"capture_id",captureId},
                    {"learning_stage","formal"},{"cause_flags",value.CauseFlags.ToString()},{"context_basis","native_status_time_unaligned_use_task_timeline"},
                    {"runtime",value.Runtime.HasValue?value.Runtime.Value.ToString():null},{"calibration",value.Calibration.HasValue?value.Calibration.Value.ToString():null},
                    {"device_connected",value.EyeDeviceConnected.HasValue?value.EyeDeviceConnected.Value.ToString():null},
                    {"native_result",value.NativeResultCode.HasValue?value.NativeResultCode.Value.ToString(CultureInfo.InvariantCulture):null}};
                if(!recorder.RecordObservation(value.PollReturnLocalSeconds,"eye_status",fields))return StatusDisposition.Faulted;
                current.StatusQueue[current.StatusHead]=null;current.StatusHead=(current.StatusHead+1)%current.StatusQueue.Length;
                current.StatusCount--;current.StatusLastAcknowledged=value.Sequence;return StatusDisposition.Event;
            }
            finally{Monitor.Exit(gate);}
        }
    }
}
