using System;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class ViveResearchEyeDiagnosticsTests
    {
        static ViveEyeRay Ray(ulong mask=3,bool origin=true,bool direction=true,Vec3? position=null,Vec3? vector=null)
        {return new ViveEyeRay(mask,origin,direction,position??new Vec3(10,20,30),vector??new Vec3(.6,0,.8));}
        static ViveProEyePoll Poll(double observed,int sequence=1,ViveEyeRay left=null,ViveEyeRay right=null,ViveEyeRay combined=null,
            ViveEyeRuntimeState runtime=ViveEyeRuntimeState.Working,ViveEyeCalibrationState calibration=ViveEyeCalibrationState.ReportedReady,
            bool connected=true,bool noUser=false,int? nativeResult=0,double? healthAt=null,int? timestamp=null)
        {
            double at=healthAt??observed;
            var diagnostics=new ViveNativePollDiagnostics(sequence,at,at,at,at,at,null,null,0,0,
                calibration==ViveEyeCalibrationState.Required,null,true,observed,at,at,0);
            var eye=new ViveEyeFrame(sequence,timestamp??sequence,observed,noUser,left??Ray(),right??Ray(),combined??Ray());
            return new ViveProEyePoll(null,eye,runtime,calibration,connected,nativeResult,1,diagnostics);
        }
        static void Unusable(ViveResearchEyeSnapshot snapshot)
        {
            foreach(var ray in new[]{snapshot.Left,snapshot.Right,snapshot.Combined})
                Check.True(!ray.Usable&&!ray.LocalOriginMetres.IsFinite&&!ray.LocalDirection.IsFinite,"invalid diagnostic retained a display ray");
        }
        public static void Register(TestSuite suite)
        {
            suite.Run("Research eye diagnostics derive per-eye Unity-local rays without mutating raw data",()=>{
                var model=new ViveResearchEyeDiagnostics();var raw=Ray(vector:new Vec3(0,0,2));
                var p=Poll(10,left:raw,right:Ray(position:new Vec3(-10,0,0)),combined:Ray());
                var result=model.Observe(p,10.01,1);
                Check.True(result.Left.Usable&&result.Right.Usable&&result.Combined.Usable);
                Check.Near(-.010,result.Left.LocalOriginMetres.X);Check.Near(.020,result.Left.LocalOriginMetres.Y);
                Check.Near(.030,result.Left.LocalOriginMetres.Z);Check.Near(1,result.Left.LocalDirection.Z);
                Check.Near(.010,result.Right.LocalOriginMetres.X);Check.Near(-.6,result.Combined.LocalDirection.X);
                Check.Near(2,raw.Direction.Z);Check.Near(10,raw.OriginMillimeters.X);Check.Equal(3UL,result.Left.ValidityMask);
                Check.Equal((int?)1,result.FrameSequence);Check.Near(.01,result.EyeAgeSeconds.Value);
            });
            suite.Run("Research eye diagnostics require each native validity mask and finite origin direction",()=>{
                var model=new ViveResearchEyeDiagnostics();
                var p=Poll(1,left:Ray(mask:2),right:Ray(direction:false),combined:Ray(vector:new Vec3(0,0,0)));
                var result=model.Observe(p,1,1);Unusable(result);
                Check.Equal("ORIGIN_INVALID",result.Left.Reason);Check.Equal("DIRECTION_INVALID",result.Right.Reason);
                Check.Equal("DIRECTION_NOT_CONVERTIBLE",result.Combined.Reason);Check.Equal("NO_VALID_RAY",result.Status);
                model.Reset();Unusable(model.Observe(Poll(1,left:Ray(position:new Vec3(Double.NaN,0,0)),
                    right:Ray(vector:new Vec3(Double.PositiveInfinity,0,1)),combined:Ray(mask:1)),1,1));
                model.Reset();result=model.Observe(Poll(1,left:Ray(mask:0)),1,1);
                Check.True(!result.Left.Usable&&result.Right.Usable&&result.Combined.Usable,"one bad eye hides valid independent channels");
            });
            suite.Run("Research diagnostic rays clear on missing stale and unavailable native status",()=>{
                var model=new ViveResearchEyeDiagnostics();var p=Poll(10);Check.True(model.Observe(p,10,1).Combined.Usable);
                Unusable(model.Observe(null,10.01,1));
                model.Reset();Check.True(model.Observe(Poll(0),.1,1).Combined.Usable);
                Unusable(model.Observe(Poll(0),.100001,1));
                foreach(var rejected in new[]{Poll(10,runtime:ViveEyeRuntimeState.Error),Poll(10,connected:false),
                    Poll(10,calibration:ViveEyeCalibrationState.Required),Poll(10,calibration:ViveEyeCalibrationState.Unknown),
                    Poll(10,noUser:true),Poll(10,nativeResult:7),Poll(10,nativeResult:null),Poll(10,healthAt:9.7),Poll(10,healthAt:10.1)})
                {model.Reset();Unusable(model.Observe(rejected,10,1));}
                model.Reset();var required=model.Observe(Poll(10,calibration:ViveEyeCalibrationState.Required),10,1);
                Check.Equal(ViveEyeCalibrationState.Required,required.Calibration);Check.Equal("CALIBRATION_REQUIRED",required.Status);
                Check.Equal(3UL,required.Combined.ValidityMask);
            });
            suite.Run("Research diagnostics distinguish missing channels from missing observations",()=>{
                var model=new ViveResearchEyeDiagnostics();var complete=Poll(1);
                var partial=new ViveEyeFrame(1,1,1,false,null,Ray(),Ray(origin:false));
                var result=model.Observe(new ViveProEyePoll(null,partial,complete.Runtime,complete.Calibration,true,0,1,complete.NativeDiagnostics),1,1);
                Check.Equal("RAY_MISSING",result.Left.Reason);Check.True(result.Right.Usable);
                Check.Equal("ORIGIN_INVALID",result.Combined.Reason);
                model.Reset();result=model.Observe(new ViveProEyePoll(null,null,complete.Runtime,complete.Calibration,true,0,1,complete.NativeDiagnostics),1,1);
                Unusable(result);Check.Equal("EYE_DATA_MISSING",result.Status);Check.True(!result.FrameSequence.HasValue&&!result.EyeAgeSeconds.HasValue);
                model.Reset();result=model.Observe(new ViveProEyePoll(null,complete.Eye,complete.Runtime,complete.Calibration,true,0,1),1,1);
                Unusable(result);Check.Equal("HEALTH_REPORT_STALE_OR_UNAVAILABLE",result.Status);
            });
            suite.Run("Research rate uses native acquisition counter rather than display repeats or SDK timestamps",()=>{
                var model=new ViveResearchEyeDiagnostics();
                var first=model.Observe(Poll(1,timestamp:Int32.MaxValue),1,100);Check.True(!first.AcquisitionRateHz.HasValue);
                ViveResearchEyeSnapshot current=null;
                for(int i=1;i<=200;i++)current=model.Observe(Poll(1,timestamp:Int32.MaxValue),1+i*.005,100);
                Check.Near(0,current.AcquisitionRateHz.Value);Unusable(current);
                model.Reset();model.Observe(Poll(0,timestamp:Int32.MaxValue),0,0);
                current=model.Observe(Poll(1,sequence:2,timestamp:Int32.MinValue),1,120);
                Check.Near(120,current.AcquisitionRateHz.Value);Check.True(current.Combined.Usable);
                Check.Equal((int?)Int32.MinValue,current.NativeTimestamp);
            });
            suite.Run("Research rate history remains bounded and removes expired samples",()=>{
                var model=new ViveResearchEyeDiagnostics();ViveResearchEyeSnapshot last=null;
                for(int i=0;i<=10000;i++)last=model.Observe(Poll(i*.01,sequence:i),i*.01,i);
                Check.True(model.BufferedRateObservations<=ViveResearchEyeDiagnostics.MaximumRateObservations);
                Check.Near(100,last.AcquisitionRateHz.Value,.00001);
                last=model.Observe(null,105,10000);Check.True(!last.AcquisitionRateHz.HasValue);Unusable(last);
            });
            suite.Run("Research diagnostics latch clock counter faults until explicit reset",()=>{
                var model=new ViveResearchEyeDiagnostics();model.Observe(Poll(10),10,50);
                Unusable(model.Observe(Poll(11,2),11,49));Unusable(model.Observe(Poll(12,3),12,51));
                Check.Equal(0,model.BufferedRateObservations);model.Reset();Check.True(model.Observe(Poll(12,3),12,1).Combined.Usable);
                Unusable(model.Observe(Poll(11,4),11,2));Unusable(model.Observe(Poll(13,5),13,3));
                foreach(double bad in new[]{Double.NaN,Double.PositiveInfinity,-1})
                {model.Reset();Unusable(model.Observe(Poll(1),bad,1));}
            });
            suite.Run("Research diagnostics cannot refresh repeated native identity or display regressed eye receipt",()=>{
                var model=new ViveResearchEyeDiagnostics();Check.True(model.Observe(Poll(5,10),5,10).Combined.Usable);
                Check.True(model.Observe(Poll(5,10),5.05,10).Combined.Usable,"same fresh snapshot may render without becoming a new acquisition");
                var repeated=model.Observe(Poll(5.06,10),5.06,11);Unusable(repeated);Check.Equal("EYE_IDENTITY_TIME_CHANGED",repeated.Status);
                model.Reset();model.Observe(Poll(10,2),10,2);
                var backwards=model.Observe(Poll(9.99,1),10.01,2);Unusable(backwards);Check.Equal("EYE_TIME_REGRESSED",backwards.Status);
                model.Reset();Unusable(model.Observe(Poll(20,3),10,3));
            });
        }
    }
}
