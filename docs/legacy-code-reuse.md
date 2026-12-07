# Reuse from the supplied Vive projects

The new contingency pilot builds on the maintained Vive-Study participant,
operator, acquisition, Photon transport and analyzer. The supplied folder
`D:\20261127ForMicheal` was inspected before adding another replay implementation.
The source folder is not modified or imported wholesale into this repository.

| Inspected source | Reuse / adaptation | Why it is not copied wholesale |
| --- | --- | --- |
| `SVRPlayground/Assets/MultiQBrush/Scripts/Networking/AvatarJointController.cs` | Retain the separation between tracked anchors and the visible avatar. The recorded head/eye pose drives the same presentation anchor as live data. | Depends on PUN ownership, scene-name searches, an older SteamVR rig and hard-coded skeleton offsets. Current Vive-Study already implements the head/eye presentation boundary. |
| `SVRPlayground/Assets/MultiQBrush/Scripts/Networking/PlayerAvatarController.cs` | Retain one owner for each tracked pose and distinct local/remote avatar presentation. | Already provided by current explicit Participant/Operator roles; replacing it would duplicate networking and reintroduce Ready Player Me download and PUN dependencies. |
| `SVRPlayground/Assets/SVRPlayground/Scripts/DummyEyeController.cs` | Preserve eye direction independently from the head and the distinction between acquired and generated behavior. | It accepts any nonzero eye direction and can generate gaze/blinks. A recorded invalid eye must remain invalid; Yoked must not silently generate a replacement. Existing Vive acquisition performs the coordinate conversion once. |
| `SVRPlayground/Assets/3DGaze/Scripts/HandAndTorsoRecorder.cs` | Adapt its sequential sample buffer and final-drain approach in `YokedTrajectoryRecorder`. | The original static list grows indefinitely and each row reopens the file. The adapter has a bounded queue, one background stream, explicit writer errors and an incomplete-file rejection path. Its movement CSV also writes torso position in the left-hand-position slot, so that format is not adopted. |
| `3DGaze/Assets/3DGaze/Scripts/DataManager.cs` | Keep timestamp, validity, eye and head fields as separate observations. Existing native acquisition is retained. | The old writer combines buffered eye samples with a later current head pose, which is unsuitable for reconstructing the presented observer pose. |
| `Avatar-Test/Assets/Scripts/FacialDataDisplay.cs` | Adapt its ordered CSV-row cursor and separation of loading from presentation in `YokedTrajectoryPlayer`. | Advancing one row per Unity `Update()` makes replay speed depend on frame rate. Its data is facial blendshapes, not a complete timed head/eye trajectory. The new cursor advances by elapsed monotonic time at exactly 1x. |
| `Avatar-Test/Assets/Scripts/FaceGlobal.cs` | Reviewed as an example of an explicit renderer mapping. | Oculus facial-expression-to-blendshape mappings do not implement the current head/eye-only manipulation. |

These are adaptations of applicable data flow and presentation patterns, not a
claim that the old folder contained a ready-to-run, scientifically matched
Yoked implementation. No vendor SDK, old Unity package, model or private
recording is copied into source control. The current `Vec3` and `Rotation`
interpolation implementations are reused rather than implementing new math.

## New source clip contract

`yoked-head-eye-v1` is a separate source-library CSV, not participant VRAW.
Metadata identifies the donor participant/session, trained observer, task,
coordinate frame, duration, source condition and clocks. The default timeline
is `participant-presented-monotonic` for adapters that sample after rendering.
The current pilot adapter explicitly supplies
`participant-received-display-request-monotonic`: it samples the received
observer pose in `Update`, when display is requested on the donor participant
machine, relative to formal block onset. This is not proof of a rendered frame.
It does **not** claim native eye tracker frequency or clock synchronization.
Optional source sequence, observer capture time and local receipt time retain
their original meanings and are never subtracted across clocks.

Head positions/rotations and eye directions must use the recorded coordinate
frame consistently. Eye direction is not head-local. A classroom/world ray must
not be rotated by the recorded head a second time. A recipient needs matching
task and geometry, another participant's clip, and enough continuous duration.

The player has no recipient-pose, task-response, speed, pause, loop or seek input.
It interpolates valid samples only across gaps up to the configured cap (default
300 ms). It explicitly reports a missing prefix, invalid head, head-only data,
an exceeded gap or end-of-clip. Replay never fills an invalid eye with valid data.
The experiment adapter owns the agreed sustained-eye-loss/block-stop policy.
The optional `ValidatePilotSource(maximumGapSeconds, maximumInvalidSeconds)`
preflight additionally rejects every invalid-head sample, matching the pilot's
immediate head-loss stop, and continuously invalid eye intervals at or above
the pilot's configured limit (initially 1 second). It measures elapsed time,
includes an invalid final sample through the declared clip end, and uses
computed validity rather than trusting flags on non-finite/non-unit geometry.
It does not erase short blinks or alter the generic player's `HeadOnly` status.

The recorder rejects overwrites, caps queued/total samples and file size, and
records a completion marker only after an explicit successful drain request.
The reader rejects incomplete/trailing/malformed files and returns their SHA256
for assignment provenance. A successful file close does not establish gaze
accuracy, complete scientific coverage or power-loss durability. Library quality
and assignment rules remain explicit pilot settings rather than inferred from
the file extension.
