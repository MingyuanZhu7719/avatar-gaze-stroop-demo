# Vive-Study Contingency Pilot

独立的新流程 `contingency-pilot-v1`，不把旧 A/B/C/D 数据重新解释为新条件。软件支持 pilot；本版双机 Vive 验收、眼睛／脸部 AOI 精度与最终研究方案仍待完成。

## 实验流程

| 内容 | 当前设置 |
| --- | --- |
| 条件 | Live、Yoked、SustainedGaze、NoAvatar；同一 task 内完成全部四条件 |
| 可选 task | InkColour、WordMeaning、SameDirection、OppositeDirection、VisualSearch；不强制一次选五种 |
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

1. 两台复制**完整同版文件夹**，打开外层 `AvatarStroopViveEyePreview.exe`。沿用登记的 SteamVR 目录和已安装 HTC/SRanipal 环境；启动器不修改系统 OpenXR 默认值。
2. 研究者勾 **This computer is the researcher / Operator**，点 **Prepare Operator and create room**；把房间码填到参与者电脑。
3. 参与者填匿名 ID、enrollment slot，选 task、时长及每个 task 的已分配 Yoked 文件，点 **Prepare study and validate assigned clips**。同一人的 ID、slot 和任务集合应保持一致；不要因退出／补测压缩 slot。
4. 研究者核对加入者后点 **Confirm this participant**。两边分别点 **Start headset classroom**，按佩戴／手柄提示操作。
5. 参与者在头显确认两项软件录制／Live 分享选择，进入 tutorial。选择版本和时间会保存；这些选择不替代伦理知情同意。
6. exam 通过后，在参与者电脑点 **Begin block**。Live 等双方当前头眼可用；其他条件允许眼动缺失并标记。每个后续 block 同样显式开始。
7. 完成后等桌面 **Writer: Closed**。CSV 位于该包 `UnityPlayer/PilotData/<participant>/<session>/`。Withdraw 保留已有部分数据；流程结束或文件关闭不等于质量验收通过。

Photon 使用专用应用版本，不能与旧 Vive-Study 2.x 或旧 WoZ development 包配对。私有 `photon-woz.local.json` 随本地包复制，不进入 Git。

## 素材库

没有真实素材时，先选 **Independent source-library session (Live only)**。用独立素材提供者 ID、同一受训研究者 ID，以及与目标实验相同 task／时长完成 Live。每块生成 `.yoked.csv`，记录来源、会话、观察者、任务、坐标、时钟和有效性。

载入时检查完成标记、SHA256、另一位参与者、任务／坐标／观察者匹配、时长、连续性和有效性。截断素材不能循环补齐。运行时再次检查，故障中断该块并记录原因。

**本版由研究者为每个 task 指定分配好的素材文件，不自动决定素材库人数或复用次数。** 采集正式数据前冻结 donor–recipient 分配表，平衡使用次数和条件顺序，不依据表现挑片。补测沿用对应来源，原始／补测分别保存。

源时间线 `participant-received-display-request-monotonic` 表示供体电脑 Unity 更新时收到并请求显示的姿态，保留来源发送时间与本地接收时间；不代表物理显示时刻、相机录像或原生眼动频率。旧工程复用逐文件说明见 [legacy-code-reuse.md](legacy-code-reuse.md)。

## 异常与分析

- Tutorial／exam 保存作答，不启动眼动录制。正式 countdown 开始采集，包括正式阶段问卷／休息；下一 task 训练前停止。
- 非 Live 眼动异常只标记，继续作答。Live 双方眼动连续不可用 1 秒中断；Live 补测前须连续恢复 3 秒。
- Live 最多保留本机收到后 300 ms 的姿态，超时中断；150–300 ms 单独记录。**这是接收后的年龄，不是端到端延迟上限**。来源／接收时钟与 RTT 分别保留，不直接相减不同电脑的时钟。
- 正式阶段头显、焦点或手柄失效达到 300 ms 中断；写入失败终止。可在该 task 原始四块后各补一次中断块，不覆盖原始数据。中断块不填完成块问卷。
- 分析器区分原始、补测、素材库、训练。主要描述表只纳入完成原始正式块；正确 RT 还要求有效展示、正值 RT。错误、超时、删失、中断分别保留。未按结果选择 RT 离群阈值，最终规则另行冻结。
- `eye_acquisition` 用于原生采样频率；`eye_observation`、`gaze_aoi` 是 Unity 观察，可能重复引用原生帧。AOI 为未经精度验收的几何命中，采用头显中心近似射线原点，不能直接当注视、互视或 dwell。
- 停止时尚未验证的眼动队列尾部明确标记，不声明末尾所有 native 帧已落盘。

每块六题为被注视、被评价、担心负面评价、观察者反应性、社会临场感、心理努力，各用 1（Strongly disagree）至 5（Strongly agree）。保留单题，不自动合成已验证量表。第 4 题 Menu 可选 CannotJudge；NoAvatar 自动记结构性不适用。

新版 `AvatarStroopAnalyzer.exe` 自动识别新 CSV，并保留旧格式支持。报告包含逐题、条件／难度、问卷、原生眼动质量、AOI 计数、重播／网络异常、配置和来源。Live–Yoked RT 差值仅作描述，不自动推断显著性。

## 开发与验收

复用隔离 Unity 项目准备流程，打包加 `--contingency-pilot`。该选项写入包标记，默认进入新版；旧包行为保持兼容。画面 fixture 入口 `AvatarStroop.Unity.Editor.PilotPresentationFixture.Run`，输出由 `STROOP_PILOT_EVIDENCE` 指定。

待完成：双机 Vive 全流程／断连验收，真实素材库试录／重播，眼睛／脸部 AOI 精度，显示／输入时延测量，以及与 Richard 冻结最终任务组合、素材分配、排除／补测规则、样本量和伦理说明。软件测试不替代上述验收。
