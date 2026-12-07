using System;
using System.Collections.Generic;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // Display-only derived rays. Invalid output contains no usable direction;
    // there is no head-forward fallback and no mutation of native payloads.
    public sealed class ViveResearchEyeRay
    {
        public bool Usable {get;private set;}
        public string Reason {get;private set;}
        public ulong ValidityMask {get;private set;}
        public Vec3 LocalOriginMetres {get;private set;}
        public Vec3 LocalDirection {get;private set;}
        internal ViveResearchEyeRay(bool usable,string reason,ulong mask,Vec3 origin,Vec3 direction)
        {Usable=usable;Reason=reason;ValidityMask=mask;LocalOriginMetres=origin;LocalDirection=direction;}
    }

    public sealed class ViveResearchEyeSnapshot
    {
        public string Status {get;internal set;}
        public ViveEyeRuntimeState Runtime {get;internal set;}
        public ViveEyeCalibrationState Calibration {get;internal set;}
        public bool EyeDeviceConnected {get;internal set;}
        public int? FrameSequence {get;internal set;}
        public int? NativeTimestamp {get;internal set;}
        public double? EyeAgeSeconds {get;internal set;}
        public long AcquisitionCount {get;internal set;}
        public double? AcquisitionRateHz {get;internal set;}
        public ViveResearchEyeRay Left {get;internal set;}
        public ViveResearchEyeRay Right {get;internal set;}
        public ViveResearchEyeRay Combined {get;internal set;}
    }

    // One owner-thread, memory-only diagnostic projection of an existing capture.
    // It starts no client, writes no data, and owns no task/network authority.
    // AcquisitionRateHz is a rolling host-time counter rate, not a device-exposure
    // frequency or a rate inferred from Unity renders or opaque SDK timestamps.
    public sealed class ViveResearchEyeDiagnostics
    {
        public const double MaximumEyeAgeSeconds=.100;
        public const int MaximumRateObservations=32;
        const double RateWindowSeconds=2,RateObservationSpacing=.100,MinimumRateSpan=.250;
        static readonly Vec3 Invalid=new Vec3(Double.NaN,Double.NaN,Double.NaN);
        struct RateObservation {internal double At;internal long Count;}
        readonly Queue<RateObservation> rate=new Queue<RateObservation>();
        bool hasTime,clockFault,counterFault,hasEye;
        double lastTime,lastRateTime,lastEyeObserved;
        long lastCount;
        int lastEyeSequence,lastEyeTimestamp;

        public int BufferedRateObservations {get{return rate.Count;}}
        public void Reset()
        {
            rate.Clear();hasTime=clockFault=counterFault=hasEye=false;
            lastTime=lastRateTime=lastEyeObserved=0;lastCount=0;lastEyeSequence=lastEyeTimestamp=0;
        }
        public ViveResearchEyeSnapshot Observe(ViveProEyePoll poll,double now,long acquisitionCount)
        {
            string global=null;double? age=null,hz=null;
            if(!Time(now)||(hasTime&&now<lastTime))clockFault=true;
            if(acquisitionCount<0||(hasTime&&acquisitionCount<lastCount))counterFault=true;
            if(clockFault)global="CLOCK_INVALID";
            else if(counterFault)global="ACQUISITION_COUNTER_RESET";
            else
            {
                while(rate.Count>0&&now-rate.Peek().At>RateWindowSeconds)rate.Dequeue();
                if(rate.Count==0||now-lastRateTime>=RateObservationSpacing)
                {
                    while(rate.Count>=MaximumRateObservations)rate.Dequeue();
                    rate.Enqueue(new RateObservation{At=now,Count=acquisitionCount});lastRateTime=now;
                }
                if(rate.Count>0)
                {
                    var first=rate.Peek();double span=now-first.At;
                    if(span>=MinimumRateSpan)hz=(acquisitionCount-first.Count)/span;
                }
                lastTime=now;lastCount=acquisitionCount;hasTime=true;
            }
            if(global!=null)rate.Clear();
            var eye=poll==null?null:poll.Eye;
            if(eye!=null&&Time(now)&&Time(eye.ObservedLocalSeconds)&&now>=eye.ObservedLocalSeconds)
                age=now-eye.ObservedLocalSeconds;
            if(global==null)
            {
                if(poll==null)global="NO_OBSERVATION";
                else if(!poll.EyeDeviceConnected)global="EYE_DEVICE_UNAVAILABLE";
                else if(poll.Runtime!=ViveEyeRuntimeState.Working)global="RUNTIME_NOT_WORKING";
                else if(poll.NativeResultCode!=0)global="NATIVE_RESULT_UNAVAILABLE";
                else if(poll.Calibration!=ViveEyeCalibrationState.ReportedReady)global="CALIBRATION_"+poll.Calibration.ToString().ToUpperInvariant();
                else if(!HealthFresh(poll.NativeDiagnostics,now))global="HEALTH_REPORT_STALE_OR_UNAVAILABLE";
                else if(eye==null)global="EYE_DATA_MISSING";
                else if(eye.NoUser)global="EYE_DATA_UNAVAILABLE";
                else if(!age.HasValue)global="EYE_TIME_INVALID";
                else if(age.Value>MaximumEyeAgeSeconds)global="EYE_DATA_STALE";
                else if(hasEye&&eye.ObservedLocalSeconds<lastEyeObserved)global="EYE_TIME_REGRESSED";
                else if(hasEye&&eye.FrameSequence==lastEyeSequence&&eye.Timestamp==lastEyeTimestamp&&eye.ObservedLocalSeconds!=lastEyeObserved)
                    global="EYE_IDENTITY_TIME_CHANGED";
                else
                {
                    hasEye=true;lastEyeSequence=eye.FrameSequence;lastEyeTimestamp=eye.Timestamp;lastEyeObserved=eye.ObservedLocalSeconds;
                }
            }
            var result=new ViveResearchEyeSnapshot {
                Status=global??"CURRENT_NATIVE_RAYS",Runtime=poll==null?ViveEyeRuntimeState.Unknown:poll.Runtime,
                Calibration=poll==null?ViveEyeCalibrationState.Unknown:poll.Calibration,
                EyeDeviceConnected=poll!=null&&poll.EyeDeviceConnected,
                FrameSequence=eye==null?(int?)null:eye.FrameSequence,NativeTimestamp=eye==null?(int?)null:eye.Timestamp,
                EyeAgeSeconds=age,AcquisitionCount=acquisitionCount,AcquisitionRateHz=hz,
                Left=Project(eye==null?null:eye.Left,global),Right=Project(eye==null?null:eye.Right,global),
                Combined=Project(eye==null?null:eye.Combined,global)
            };
            if(global==null&&!result.Left.Usable&&!result.Right.Usable&&!result.Combined.Usable)result.Status="NO_VALID_RAY";
            return result;
        }
        static bool HealthFresh(ViveNativePollDiagnostics health,double now)
        {
            if(health==null||health.StatusResult!=0||health.CalibrationResult!=0||health.CalibrationNeeded!=false)return false;
            var end=health.CallbackBased?health.HealthQueryCompletedLocalSeconds:health.CalibrationReturnedLocalSeconds;
            return end.HasValue&&Time(end.Value)&&end.Value<=now&&now-end.Value<=ViveNativePollDiagnostics.MaximumCachedHealthAgeSeconds;
        }
        static ViveResearchEyeRay Project(ViveEyeRay ray,string unavailable)
        {
            ulong mask=ray==null?0:ray.ValidityMask;
            if(unavailable!=null)return new ViveResearchEyeRay(false,unavailable,mask,Invalid,Invalid);
            if(ray==null)return new ViveResearchEyeRay(false,"RAY_MISSING",mask,Invalid,Invalid);
            if(!ray.OriginReportedValid||(mask&1UL)==0)return new ViveResearchEyeRay(false,"ORIGIN_INVALID",mask,Invalid,Invalid);
            if(!ray.DirectionReportedValid||(mask&2UL)==0)return new ViveResearchEyeRay(false,"DIRECTION_INVALID",mask,Invalid,Invalid);
            if(!ray.OriginMillimeters.IsFinite)return new ViveResearchEyeRay(false,"ORIGIN_NONFINITE",mask,Invalid,Invalid);
            Vec3 unit;
            if(!ViveProEyeSdkDirection.TryGetUnitDirection(ray.Direction,out unit))
                return new ViveResearchEyeRay(false,"DIRECTION_NOT_CONVERTIBLE",mask,Invalid,Invalid);
            var origin=ray.OriginMillimeters;
            return new ViveResearchEyeRay(true,"CURRENT_NATIVE_RAY",mask,
                new Vec3(-origin.X*.001,origin.Y*.001,origin.Z*.001),new Vec3(-unit.X,unit.Y,unit.Z));
        }
        static bool Time(double value){return !Double.IsNaN(value)&&!Double.IsInfinity(value)&&value>=0;}
    }
}
