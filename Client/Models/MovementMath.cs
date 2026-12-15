using Library;
using System;
using System.Drawing;

namespace Client.Models
{
    /// <summary>
    /// 纯静态移动数学与状态守卫工具类。
    ///
    /// 与 UI / WinForms / Android 宿主完全解耦：MapObject、MapControl.AutoWalk、Helper.FollowPath
    /// 与 Tests\MovementChecks 共用同一份实现，避免"引擎一套公式、测试另一套公式"。
    /// 无状态、无分配（返回 ValueTuple / Point / bool）。
    /// </summary>
    public static class MovementMath
    {
        /// <summary>
        /// 返回某方向移动时，用于将"已前跳到目标格的坐标"拉回起点的单位方向符号 (xSign, ySign)。
        /// 与 MapObject.UpdateFrame 原有 8 方向约定完全一致：
        /// Up=(0,+1), UpRight=(-1,+1), Right=(-1,0), DownRight=(-1,-1),
        /// Down=(0,-1), DownLeft=(+1,-1), Left=(+1,0), UpLeft=(+1,+1)。
        /// 未知方向返回 (0, 0)。
        /// </summary>
        public static (int XSign, int YSign) GetOffsetSign(MirDirection direction)
        {
            switch (direction)
            {
                case MirDirection.Up: return (0, 1);
                case MirDirection.UpRight: return (-1, 1);
                case MirDirection.Right: return (-1, 0);
                case MirDirection.DownRight: return (-1, -1);
                case MirDirection.Down: return (0, -1);
                case MirDirection.DownLeft: return (1, -1);
                case MirDirection.Left: return (1, 0);
                case MirDirection.UpLeft: return (1, 1);
                default: return (0, 0);
            }
        }

        /// <summary>
        /// 计算 Moving / Pushed 动作在当前帧的像素偏移量 MovingOffSet。
        /// - smoothMove == true：按 elapsedMs 在 [0, totalDurationMs] 内线性插值（totalDurationMs &lt;= 0 返回 Point.Empty）。
        /// - smoothMove == false：按离散帧 (frameCount - (frame + 1)) / frameCount 计算（frameCount &lt;= 0 返回 Point.Empty，frame 钳制到 [0, frameCount - 1]）。
        /// - reversed == true 时对结果取反（对应 MirAction.Pushed）。
        /// - moveDistance &lt;= 0 时返回 Point.Empty。
        /// </summary>
        public static Point ComputeMovingOffSet(
            MirDirection direction,
            int moveDistance,
            int cellWidth,
            int cellHeight,
            bool smoothMove,
            int frame,
            int frameCount,
            double elapsedMs,
            double totalDurationMs,
            bool reversed)
        {
            if (moveDistance <= 0) return Point.Empty;

            (int xSign, int ySign) = GetOffsetSign(direction);

            // 未知方向：不动，避免出现"反向乱跳"
            if (xSign == 0 && ySign == 0) return Point.Empty;

            int x = 0;
            int y = 0;

            if (smoothMove)
            {
                if (totalDurationMs <= 0 || double.IsNaN(totalDurationMs)) return Point.Empty;

                // 帧起始时间可能因 frameStartDelay 落在未来（elapsed &lt; 0），
                // 也可能因为卡帧远远超过动画总长；统一钳制到 [0, totalDurationMs]。
                double elapsed = elapsedMs;
                if (double.IsNaN(elapsed)) elapsed = 0;
                if (elapsed < 0) elapsed = 0;
                if (elapsed > totalDurationMs) elapsed = totalDurationMs;

                double remaining = totalDurationMs - elapsed;

                // 与 MapObject.UpdateFrame 原公式保持完全一致的运算顺序（先除后乘），
                // 避免改成"比例相乘"后在不同步长下出现 1px 抖动。
                x = (int)(((cellWidth * moveDistance) / totalDurationMs) * remaining) * xSign;
                y = (int)(((cellHeight * moveDistance) / totalDurationMs) * remaining) * ySign;
            }
            else
            {
                if (frameCount <= 0) return Point.Empty;

                int clampedFrame = frame;
                if (clampedFrame < 0) clampedFrame = 0;
                if (clampedFrame > frameCount - 1) clampedFrame = frameCount - 1;

                int remainingFrames = frameCount - (clampedFrame + 1);

                // 原公式用 float 除法，这里保持 float，保证离散模式逐帧像素与原版完全一致。
                x = (int)(cellWidth * moveDistance / (float)frameCount * remainingFrames) * xSign;
                y = (int)(cellHeight * moveDistance / (float)frameCount * remainingFrames) * ySign;
            }

            if (reversed)
            {
                x = -x;
                y = -y;
            }

            return new Point(x, y);
        }

        /// <summary>
        /// 在 SetAction(MirAction.Moving / Pushed) 刚把 CurrentLocation 切到目标格、尚未运行 UpdateFrame 前，
        /// 立即计算初始 MovingOffSet（等价 elapsedMs = 0, frame = 0），彻底杜绝首帧前跳到 (0,0) 再被拉回。
        /// </summary>
        public static Point ComputeInitialMovingOffSet(
            MirDirection direction,
            int moveDistance,
            int cellWidth,
            int cellHeight,
            bool smoothMove,
            int frameCount,
            double totalDurationMs,
            bool reversed)
        {
            return ComputeMovingOffSet(
                direction,
                moveDistance,
                cellWidth,
                cellHeight,
                smoothMove,
                0,
                frameCount,
                0,
                totalDurationMs,
                reversed);
        }

        /// <summary>
        /// 与服务端 MapObject.CanMove 与 PC 端 MapControl.ProcessInput 对齐的客户端控场禁移判定。
        /// 任意一项成立（死亡 / 麻痹 / 禁锢 / 幽灵定身 WraithGrip / 束缚 Binding / 龙咆 DragonRepulse / 元素飓风 ElementalHurricane）返回 true。
        /// </summary>
        public static bool IsMovementBlockedByStatus(
            bool dead,
            PoisonType poison,
            bool hasDragonRepulse,
            bool hasElementalHurricane)
        {
            if (dead) return true;

            if ((poison & PoisonType.Paralysis) != 0) return true;
            if ((poison & PoisonType.WraithGrip) != 0) return true;
            if ((poison & PoisonType.Containment) != 0) return true;
            if ((poison & PoisonType.Binding) != 0) return true;

            if (hasDragonRepulse) return true;
            if (hasElementalHurricane) return true;

            return false;
        }

        /// <summary>
        /// 判断本次坐标变化是否属于"服务端打回弹回（A -&gt; B 后在 windowMs 内又 B -&gt; A）"。
        /// 要求：lastStepAt != DateTime.MinValue、0 &lt;= (now - lastStepAt).TotalMilliseconds &lt; windowMs，
        /// 且 currentLocation == lastStepOrigin。
        /// </summary>
        public static bool IsBounceBack(
            Point lastStepOrigin,
            Point currentLocation,
            DateTime lastStepAt,
            DateTime now,
            double windowMs = 300.0)
        {
            if (lastStepAt == DateTime.MinValue) return false;
            if (windowMs <= 0) return false;

            double elapsed = (now - lastStepAt).TotalMilliseconds;

            if (elapsed < 0) return false;
            if (elapsed >= windowMs) return false;

            return currentLocation == lastStepOrigin;
        }
    }
}
