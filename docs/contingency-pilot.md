# Vive-Study Contingency Pilot 3.2.0

3.2.0 更新了 Live 眼动异常处理、双向计时、题单和分析规则。保留 `contingency-pilot-v1` 标记和 CSV 表头，用 `live_eye_policy`、`stimulus_version` 和 `rt_basis` 区分新旧记录。两台电脑均使用 3.2.0。旧 A/B/C/D 数据仍按原方案分析。双机 Vive 验收、眼睛／脸部 AOI 精度与最终研究方案仍待完成。

**第一次使用且还没有重播素材时，先选 Source library。** 已按参与者和任务分配好素材后，选 Study 运行四条件实验。两种模式都需要研究者和参与者两台电脑。

## 实验流程

| 内容 | 当前设置 |
| --- | --- |
| 条件 | Study 每个任务依次完成 Live、Yoked、Sustained gaze、No avatar 四种条件，实际顺序由分配决定。Source library 每个任务仅运行 Live |
| 可选 task | Ink colour、Word meaning、Same direction、Opposite direction、Visual search，可选一种或多种 |
| 正式 block | 默认 120 秒，5 秒倒计时；截止未完成题记 Censored，不记错 |
| 训练 | 当前 task 无限 tutorial，逐题反馈与正确答案；10 题 exam，8/10 通过，失败返回 tutorial，可重考 |
| 休息 | 每块问卷后至少 30 秒，再由参与者确认继续 |
| 分配 | 匿名 P001–P999；独立 enrollment slot 固定顺序与题单。task 使用 Williams 顺序，条件／题单复用既有平衡分配 |
| 题目比例 | 颜色每完整 24 题序列一半冲突、一半不冲突；搜索一半 12、一半 24 背包。定时截止后的实际前缀不保证恰好 50:50，分析按实际记录分层 |
| 方向题 | 单箭头，按同方向／相反方向；每完整四题组覆盖四方向。这是反应规则兼容性任务，不称为颜色 Stroop 或 flanker |
| 超时 | 搜索阵列展示后 30 秒；颜色与方向无额外单题超时，受 block 截止约束 |
| 输入 | 颜色／方向用触控板，搜索用射线＋扳机。扳机不暂停。四色只在颜色任务的作答画面显示 |

Live 使用研究者当前头姿和眼方向。Yoked 使用另一位独立素材参与者的 Live 会话中观察者头像的轨迹，按时间戳 **1 倍速连续重播**，不依据当前参与者改变速度或动作。SustainedGaze 固定观察者位置，头和眼始终朝当前参与者头部；不是人工 WoZ。NoAvatar 隐藏头像，只传流程状态，不传参与者姿态、题目、回答或成绩。

研究者在白板右侧，Live 时看参与者头像。当前实现不向研究者发送题目／成绩，其他条件不显示参与者实时姿态。沿用现有教室坐标和 Vive 手柄模型。

## 两台电脑启动

两台电脑都复制**完整同版文件夹**，打开外层 `AvatarStroopViveEyePreview.exe`。程序沿用登记的 SteamVR 目录和已安装的 HTC/SRanipal 环境，启动器不修改系统 OpenXR 默认值。打开程序不会自动联网、启动头显或录制。如需检查眼动，先用首页的 **Eye tools**，退出检查后再开始设置。

### 配对与分配

1. 研究者电脑在 **Operator** 下点 **Create room**，将 8 位房间码交给参与者电脑旁的研究者。
2. 参与者电脑在 **Participant** 下点 **Set up session**。由研究者核对以下设置，避免参与者提前看到条件顺序或素材来源。

| 页面 | 研究者操作 |
| --- | --- |
| **Session** | 选择 **Study** 或 **Source library**，填匿名 ID（P001–P999）、enrollment slot（首位为 0）和受训研究者的 observer ID。同一人沿用原 ID、slot 和任务集合。退出或补测后不要重排 slot |
| **Tasks** | 选择任务，确认每块秒数、题目提示、手柄四色与补测设置。默认每块 120 秒 |
| **Clips** | 仅 Study 显示。逐任务点 **Browse** 或粘贴已分配的 `.yoked.csv` 路径。每个任务都需要匹配的素材 |
| **Review** | 核对实际平衡后的任务与条件顺序，输入房间码。点 **Join room** 后才读取并核验素材，再尝试连接。预览顺序无需读取素材 |

3. 研究者电脑确认加入者无误后点 **Confirm participant**。两边分别点 **Start headset**，按佩戴和手柄提示操作。

### 训练、正式任务与结束

1. 参与者在头显中分别确认任务录制、眼动与 Live 分享选择，再进入 tutorial。选择版本和时间会保存。研究知情同意需另行完成。
2. 练习考试通过后，在参与者电脑点 **Begin block**。每个正式块均由研究者显式开始。Live 需双方当前头姿与眼动可用，其他条件允许眼动缺失并标记。需要排查时展开 **Details**。
3. 如需提前退出，点 **Withdraw**。已有部分数据会保留。
4. 会话结束后，等参与者电脑 CSV 写入状态变为 **Closed**，再点 **Open CSV**。文件位于该包 `UnityPlayer/PilotData/<participant>/<session>/`。仍需检查完整性和数据质量。

Photon 应用版本更新为 `avatar-contingency-pilot-2`，无法与 3.1 或更早版本配对。私有 `photon-woz.local.json` 随本地包复制，不进入 Git。

## 素材库

在 **Session** 选择 **Source library**。用独立素材提供者 ID、同一受训研究者 ID，以及与目标实验相同的 task 和时长完成 Live。每块生成 `.yoked.csv`，记录来源、会话、观察者、任务、坐标、时钟和有效性。

载入时计算 SHA-256，核验完成标记、来源是否为另一位参与者、任务／坐标／观察者是否匹配、时长、连续性和有效性。截断素材不能循环补齐。运行时再次检查，故障中断该块并记录原因。

**本版由研究者为每个 task 指定分配好的素材文件，不自动决定素材库人数或复用次数。** 采集正式数据前冻结 donor–recipient 分配表，平衡使用次数和条件顺序，不依据表现挑片。补测沿用对应来源，原始／补测分别保存。

源时间线 `participant-received-display-request-monotonic` 表示供体电脑 Unity 更新时收到并请求显示的姿态，保留来源发送时间与本地接收时间；不代表物理显示时刻、相机录像或原生眼动频率。旧工程复用逐文件说明见 [legacy-code-reuse.md](legacy-code-reuse.md)。

## 异常与分析

- Tutorial／exam 保存作答，不启动眼动录制。正式 countdown 开始采集，包括正式阶段问卷／休息；下一 task 训练前停止。
- Live 开始前检查双方眼动。开始倒计时后，任一方眼动不可用，对应头像改用头部朝向，恢复后自动切回。即使倒计时结束时眼动缺失，头姿和设备有效仍可答题。其他条件的眼动异常只标记。
- 从正式题开始累计。每次缺失记录 `live_eye_fallback` 和原因。连续任一方缺失满 1 秒（含两端交替、期间未同时恢复）记录 `live_eye_degradation`。该块完成问卷、保留得分和原始记录，恢复后仍标记 `live_degraded=true`，不自动补测、不进入主要配对、不生成完成的重播片段。Source library 出现这种情况时需另录素材。短缺失单独统计。降级时长从该段首个缺失时刻计至恢复或正式块结束。因其他故障补测 Live 前仍须稳定 3 秒。
- Live 最多保留本机收到后 300 ms 的姿态，超时中断；150–300 ms 单独记录。**这是接收后的年龄，不是端到端延迟上限**。来源／接收时钟与 RTT 分别保留，不直接相减不同电脑的时钟。
- 正式阶段头显、焦点或手柄失效达到 300 ms 中断；写入失败终止。可在该 task 原始四块后各补一次中断块，不覆盖原始数据。中断块不填完成块问卷。
- 分析器区分原始、补测、素材库、训练。主要描述表只纳入完成原始正式块；正确 RT 还要求有效展示、正值 RT。错误、超时、删失、中断分别保留。未按结果选择 RT 离群阈值，最终规则另行冻结。
- `eye_acquisition` 用于原生采样频率；`eye_observation`、`gaze_aoi` 是 Unity 观察，可能重复引用原生帧。AOI 为未经精度验收的几何命中，采用头显中心近似射线原点，不能直接当注视、互视或 dwell。
- 停止时尚未验证的眼动队列尾部明确标记，不声明末尾所有 native 帧已落盘。

### 3.2 数据检查

- 各任务、训练轮次、正式题单、题组和补测使用独立的确定性随机序列（`contingency-stimuli-v2`）。单个刺激仍可重复。作答时间采用控制器读取返回时的本机单调时钟，避免把当帧后续网络与录制开销加进 RT。仍需验证物理显示和按键延迟。
- 先看 `block_audit.csv`，区分计划、真正开始、完成、丢失和补测。降级块在 `blocks.csv` 保留描述统计。`contrasts.csv` 仅在同一匿名编号、同一会话、同一任务内比较各一个有效原始 Live 和 Yoked。重复会话不会拼接。分析前还要核对题单版本、有效题数和缺失率。
- `gaze_distribution.csv` 分块报告显示端头像视线朝向头显的时间比例、转入次数、头部与视线角速度、双向朝向代理、有效观测秒数和延迟。仅计相邻有效帧，间隔超过 100 ms 不跨越。头像视线与指向头显方向夹角暂定 8° 内视为朝向。回退头姿不计作有效眼动。Sustained 是程序生成，No avatar 不适用。旧文件无显示轴时留空。
- `gaze_responses.csv` 检查参与者从任务区转向头像脸部或眼睛的事件（间隔 ≤0.5 秒、维持 ≥0.1 秒、相邻起点至少 2 秒）。当时头像已经朝向参与者的事件单列。在 0.3 至 2 秒内转向并持续 ≥0.1 秒记一次回应，另取同块向后平移 5 秒的窗口作探索性对照。缺失、截断或没有机会时不推断无回应。以上均为待 pilot 验证的几何与时间代理，不能认定真实互视、因果关系或研究者反应时间。
- `live_pose` 的 `application_round_trip_seconds` 由参与者端按回传序号对齐本机发送与收到的时间，同一回传仅取首次观测。它包含两程数据传输与程序调度，不能作为物理显示延迟。300 ms 本地保留限制独立生效。

每块六题为被注视、被评价、担心负面评价、观察者反应性、社会临场感、心理努力，各用 1（Strongly disagree）至 5（Strongly agree）。保留单题，不自动合成已验证量表。第 4 题 Menu 可选 CannotJudge；NoAvatar 自动记结构性不适用。

新版 `AvatarStroopAnalyzer.exe` 自动识别新 CSV，并保留旧格式支持。报告包含逐题、条件／难度、问卷、原生眼动质量、AOI 计数、重播／网络异常、配置和来源。Live–Yoked RT 差值仅作描述，不自动推断显著性。

## 开发与验收

复用隔离 Unity 项目准备流程，打包加 `--contingency-pilot`。该选项写入包标记，默认进入新版。旧包行为保持兼容。

| 模块 | 分工 |
| --- | --- |
| `PilotStudySetup`、`PilotSetupPanel` | 编辑草稿、校验输入、预览实际平衡顺序。每次启动须填写匿名编号和分配槽位，避免误用上次设置。核验通过后才向运行时交付固定配置和素材 |
| `PilotRunPanel`、`PilotConsole` | 桌面只读当前帧的设备状态并提交明确命令。头显输入由 `PilotInput` 单独读取，避免桌面重复消耗同一次按键 |
| `PilotSession`、`PilotBlockAdmission` | 前者管理实验阶段与计时。后者在下一帧重新核对同一个块和就绪条件，过期点击不自动重试 |
| `PilotLink`、`PilotSources`、`PilotRecording`、`PilotCapture` | 分离网络、头像驱动、文件生命周期和眼动。中断的 Live 素材保留原始记录，不写可重播的完成标记 |

开发验收在配置完的隔离 Unity 项目里运行，均保留图形支持。

- `AvatarStroop.Unity.Editor.PilotConsoleFixture.ValidateGui` 使用 `-batchmode`，由测试自行退出，勿加 `-quit`。覆盖两种窗口尺寸、前后导航、设置校验、同位置按钮切换和退出确认。只检查命令，不发起真实连接。
- `AvatarStroop.Unity.Editor.PilotPresentationFixture.Run` 使用 `-batchmode -quit`，输出由 `STROOP_PILOT_EVIDENCE` 指定。检查画面、渲染可见性、响应与清理流程。

待完成：双机 Vive 全流程／断连验收，真实素材库试录／重播，眼睛／脸部 AOI 精度，显示／输入时延测量，以及与 Richard 冻结最终任务组合、素材分配、排除／补测规则、样本量和伦理说明。软件测试不替代上述验收。
