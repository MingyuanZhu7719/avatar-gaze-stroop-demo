#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using AvatarStroop.Core;
using AvatarStroop.Runtime;

namespace AvatarStroop.Tests
{
    public static class PilotGazeAnalysisTests
    {
        // 20 Hz synthetic participant clock. Board -> face at 0.5 s, an
        // observer reorientation at 1 s and no return in the shifted window.
        static PilotGazeAnalysis.Block Run(int count=170,int missing=-1,bool already=false)
        {
            var b=new PilotGazeAnalysis.Block();
            for(int i=0;i<count;i++)
            {
                bool toward=already||i>=20&&i<40;
                b.Frames.Add(new PilotGazeAnalysis.Frame{
                    Time=i/20d,Participant=true,Avatar=i!=missing,Board=i<10,Face=i>=10&&i<30,Toward=toward,
                    Head=new Vec3(0,0,1),Eye=toward?new Vec3(0,0,1):new Vec3(1,0,0)
                });
            }
            return b;
        }
        public static void Register(TestSuite suite)
        {
            suite.Run("Pilot gaze measures participant-led return and separate shifted control",()=>{
                var s=PilotGazeAnalysis.Measure(Run(),(t,shift,status,delay)=>{
                    Check.Near(.5,t);
                    if(shift==0){Check.Equal("response",status);Check.Near(.5,delay.Value);}
                    else{Check.Near(5,shift);Check.Equal("no_response",status);Check.True(!delay.HasValue);}
                });
                Check.Near(1,s.Toward);Check.Equal(1,s.Entries);Check.Near(.5,s.Mutual);
                Check.Near(180,s.EyeDegrees);Check.Near(0,s.HeadDegrees);
                Check.Equal(1,s.Looks);Check.Equal(1,s.Eligible);Check.Equal(1,s.Replies);
                Check.Equal(1,s.ShiftEligible);Check.Equal(0,s.ShiftReplies);
            });
            suite.Run("Pilot gaze excludes missing data, ongoing gaze and clipped windows from response denominators",()=>{
                foreach(var b in new[]{Run(35),Run(missing:39),Run(already:true)})
                {
                    var s=PilotGazeAnalysis.Measure(b,(t,shift,status,delay)=>Check.True(!delay.HasValue));
                    Check.Equal(1,s.Looks);Check.Equal(0,s.Eligible);Check.Equal(0,s.Replies);
                }
                var gap=Run();gap.Frames.RemoveRange(15,5);
                var result=PilotGazeAnalysis.Measure(gap,(t,shift,status,delay)=>{});
                Check.Equal(0,result.Eligible);Check.Near(.3,result.GapSeconds);
            });
            suite.Run("Pilot gaze missing participant looks or invalid time never fabricate responses",()=>{
                var b=Run(10);
                var s=PilotGazeAnalysis.Measure(b,(t,shift,status,delay)=>Check.True(false));
                Check.Equal(0,s.Looks);Check.Equal(0,s.Eligible);
                b=Run();b.Unordered=true;
                Check.Near(0,PilotGazeAnalysis.Measure(b,(t,shift,status,delay)=>Check.True(false)).Avatar);
            });
            suite.Run("Pilot gaze export omits fallback duration from valid avatar and deduplicates echoed samples",()=>{
                var a=new PilotStudyAnalysis{ParticipantId="P005",SessionId="gaze-test"};
                a.Audit.Add(new PilotBlockAudit{Index="0",Task="InkColour",Attempt="1",Condition="Live",Terminal="block_completed"});
                var f=new Dictionary<string,string>{
                    {"phase","Formal"},{"task","InkColour"},{"block_index","0"},{"block_attempt","1"},{"condition","Live"},
                    {"avatar_visible","true"},{"avatar_gaze_valid","true"},{"avatar_gaze_mode","live"},
                    {"avatar_eye_origin","0/0/0"},{"world_origin","0/0/1"},{"avatar_gaze_direction","0/0/1"},
                    {"avatar_head_forward","0/0/1"},{"aoi_schema","pilot-exclusive-surface-proxy-v1"},
                    {"aoi_reason","valid_surface_proxy"},{"aoi_category","task"},{"source_phase","Formal"},
                    {"echo_sequence","22"},{"application_round_trip_seconds","0.25"}
                };
                a.Gaze.Accept("gaze_aoi",0,f);a.Gaze.Accept("gaze_aoi",.05,f);
                f["held_over_150ms"]="True";f["held_over_300ms"]="False";
                a.Gaze.Accept("live_pose",.05,f);
                f["held_over_300ms"]="True";
                a.Gaze.Accept("live_pose",.07,f);
                f["avatar_gaze_mode"]="head_forward";
                a.Gaze.Accept("gaze_aoi",.1,f);a.Gaze.Accept("gaze_aoi",.15,f);
                var temp=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"gaze-export-"+System.Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(temp);
                try
                {
                    PilotGazeAnalysis.Write(new[]{a},temp,System.Threading.CancellationToken.None);
                    var csv=System.IO.File.ReadAllLines(System.IO.Path.Combine(temp,"gaze_distribution.csv"));
                    string[] cols=csv[0].Split(','),row=csv[1].Split(',');
                    System.Func<string,string> cell=field=>row[System.Array.IndexOf(cols,field)].Trim('"');
                    Check.Equal("1",cell("echo_count"));Check.Equal("0.25",cell("application_round_trip_median_seconds"));
                    Check.Equal("0.05",cell("avatar_valid_s"));Check.Equal("1",cell("avatar_toward_fraction"));
                    Check.Equal("",cell("response_fraction"));Check.Equal("2",cell("live_pose_rows"));
                    Check.Equal("2",cell("held_over_150ms_rows"));Check.Equal("1",cell("held_over_300ms_rows"));
                    // Older recordings without the new flag must not imply zero warnings.
                    f.Remove("held_over_300ms");
                    a.Gaze.Accept("live_pose",.16,f);
                    string legacy=System.IO.Path.Combine(temp,"partial-flags");
                    System.IO.Directory.CreateDirectory(legacy);
                    PilotGazeAnalysis.Write(new[]{a},legacy,System.Threading.CancellationToken.None);
                    row=System.IO.File.ReadAllLines(System.IO.Path.Combine(legacy,"gaze_distribution.csv"))[1].Split(',');
                    Check.Equal("",cell("held_over_300ms_rows"));
                }
                finally{System.IO.Directory.Delete(temp,true);}
            });
        }
    }
}
#endif
