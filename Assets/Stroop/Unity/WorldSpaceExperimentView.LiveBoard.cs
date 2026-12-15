using AvatarStroop.Core;
using AvatarStroop.Runtime;
using UnityEngine;

namespace AvatarStroop.Unity
{
    public sealed partial class WorldSpaceExperimentView
    {
        Transform observerBoardContents, observerSearch;
        TextMesh observerRule, observerSymbol, observerCueLabel;
        VisualSearchBag observerExample;
        VisualSearchBag[] observerSlots;
        PilotPrompt lastDisplayedPrompt;
        string lastDisplayedRule;

        void ConfigureStudioBoard(bool isOperator)
        {
            // Pivot the operator copy about the true task centre. Looking at
            // the prompt then sends the same world ray as looking at the task
            // in the participant's room. No camera-locked prompt or second clock.
            var towards = TaskDisplayPosition - PilotObserverEyePosition;
            towards.y = 0;
            var rotation = isOperator ? Quaternion.LookRotation(towards,Vector3.up) : Quaternion.identity;
            studioBoard.localRotation = rotation;
            studioBoard.localPosition = TaskDisplayPosition + rotation*(BoardPosition-TaskDisplayPosition);
            if (!isOperator)
            {
                if (observerBoardContents != null) observerBoardContents.gameObject.SetActive(false);
                return;
            }
            if (observerBoardContents != null) return;
            observerBoardContents=Child("Live observer board",studioBoard,TaskDisplayPosition-BoardPosition);
            observerBoardContents.gameObject.SetActive(false);
            // None of these renderers has a stimulus witness or input target.
            observerRule=Text("Observer task",observerBoardContents,new Vector3(0,.295f,-.01f),.009f,68,PilotHint);
            observerSymbol=Text("Observer stimulus",observerBoardContents,Vector3.zero,.025f,100,Color.white);
            observerSearch=Child("Observer backpacks",observerBoardContents,new Vector3(0,.079f,-.016f));
            observerSearch.localScale=Vector3.one*.568f;
            Primitive("Search surface",PrimitiveType.Cube,observerSearch,new Vector3(0,.052f,.012f),
                new Vector3(1.386f,.938f,.008f),new Color(.93f,.94f,.91f));
            var dark=new Color(.10f,.14f,.18f);
            observerCueLabel=Text("Observer search cue",observerSearch,new Vector3(-.096f,.391f,-.027f),.0092f,64,dark);
            observerExample=BuildSearchBag("Observer example",observerSearch,new Vector3(.455f,.393f,-.02f));
            observerSlots=new VisualSearchBag[VisualSearchTrial.Columns*VisualSearchTrial.Rows];
            for(int i=0;i<observerSlots.Length;i++)
                observerSlots[i]=BuildSearchBag("Observer slot "+i,observerSearch,VisualSearchSlotPosition(i));
        }

        void RefreshStudioBoard(bool notice)
        {
            if(observerBoardContents==null)return;
            var prompt=pilotPeer?.Prompt;
            if(notice || pilotParticipantDelayed || prompt==null || !prompt.Matches(pilotPeer))
            {
                observerBoardContents.gameObject.SetActive(false);
                lastDisplayedPrompt=null;
                return;
            }
            if(prompt.SameDisplay(lastDisplayedPrompt) && lastDisplayedRule==pilotPeer.Task) return;
            lastDisplayedPrompt=prompt;
            lastDisplayedRule=pilotPeer.Task;
            bool search=prompt.IsArray||prompt.IsTarget;
            observerSearch.gameObject.SetActive(search);
            observerRule.gameObject.SetActive(!search);
            observerSymbol.gameObject.SetActive(!search);
            if(search)
            {
                observerCueLabel.text=prompt.IsTarget?"Target preview":"Find this backpack";
                ConfigureSearchBag(observerExample,prompt.TargetColour,prompt.TargetPattern);
                for(int i=0;i<observerSlots.Length;i++)
                {
                    var bag=observerSlots[i];
                    bool present=prompt.TryItem(i,out var colour,out var pattern);
                    bag.Root.gameObject.SetActive(present);
                    if(present)ConfigureSearchBag(bag,colour,pattern);
                }
            }
            else
            {
                PilotTask task;
                if(!System.Enum.TryParse(pilotPeer.Task,out task))
                {
                    observerBoardContents.gameObject.SetActive(false);
                    return;
                }
                observerRule.text=PilotTaskName(task);
                observerSymbol.text=prompt.IsWord?prompt.Word.ToString().ToUpperInvariant():PilotArrow(prompt.Arrow);
                observerSymbol.color=prompt.IsWord?Ink(prompt.Ink):Color.white;
                observerSymbol.characterSize=prompt.IsWord ? .021f : .030f;
            }
            observerBoardContents.gameObject.SetActive(true);
        }
    }
}
