using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

using Client.Envir;
using Client.Models;
using Library;
using Library.SystemModels;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 地图内点击寻路（手机端"点大地图自动走过去"）。
    ///
    /// PC 端点地走路靠按住鼠标 + <see cref="ProcessInput"/> 每帧朝鼠标方向迈一步，
    /// 手机上在大地图里点一下只能得到"目标格"，没有连续的鼠标方向可用，
    /// 所以这里补一条真正的寻路：BFS 绕开障碍算出路径，再一格一格发 Moving。
    /// 走不通的格子（栅栏/水/建筑）与点地走路共用同一个 Cells[].Blocking() 判定，
    /// 不会出现"客户端以为能走、服务器打回"的情况。
    /// </summary>
    public sealed partial class MapControl
    {
        private const int AutoWalkSearchRadius = 40;      // BFS 搜索半径（格），一腿最多走这么远
        private static readonly TimeSpan AutoWalkRepath = TimeSpan.FromMilliseconds(400);

        private readonly List<Point> _autoWalkPath = new List<Point>();
        private Point _autoWalkTarget;
        private bool _autoWalkActive;
        private DateTime _nextAutoWalkRepathAt = DateTime.MinValue;

        public bool AutoWalkActive => _autoWalkActive;
        public Point AutoWalkTarget => _autoWalkTarget;

        /// <summary>设置目标格并开始自动走过去。返回 false 表示目标不可达/参数无效。</summary>
        public bool WalkTo(Point target)
        {
            if (User == null) return false;

            if (target.X < 0 || target.Y < 0 || target.X >= Width || target.Y >= Height) return false;

            // 手动单触寻路优先于服务端跨图寻路：不取消的话两边会互相抢控制权，
            // 表现为人物被 S.UserLocation 来回拉回。
            GameScene.Game?.CancelAutoPath();

            _autoWalkTarget = target;
            _autoWalkActive = true;
            _autoWalkPath.Clear();
            _nextAutoWalkRepathAt = DateTime.MinValue;

            Shared.Rendering.SilkVulkan.VulkanHost.WriteLog(
                $"walkto ({target.X},{target.Y}) map={Width}x{Height} user=({User.CurrentLocation.X},{User.CurrentLocation.Y})");

            return true;
        }

        public void CancelWalk()
        {
            _autoWalkActive = false;
            _autoWalkPath.Clear();
        }

        /// <summary>由 GameScene.Process 每帧调用。</summary>
        public void ProcessAutoWalk()
        {
            if (!_autoWalkActive) return;

            if (User == null || User.Dead)
            {
                CancelWalk();
                return;
            }

            // 死亡/麻痹/禁锢/幽灵定身/束缚/龙咆/元素飓风：统一走 MovementMath，等状态结束再走
            if (MovementMath.IsMovementBlockedByStatus(
                    User.Dead,
                    User.Poison,
                    User.Buffs.Any(x => x.Type == BuffType.DragonRepulse),
                    User.VisibleBuffs.ContainsKey(BuffType.ElementalHurricane)))
                return;

            if (User.CurrentLocation == _autoWalkTarget)
            {
                CancelWalk();
                return;
            }

            if (_autoWalkPath.Count == 0 || CEnvir.Now >= _nextAutoWalkRepathAt)
            {
                _nextAutoWalkRepathAt = CEnvir.Now + AutoWalkRepath;
                BuildAutoWalkPath();
            }

            // 已经站到下一格上了就把它弹掉（服务器确认后 CurrentLocation 才更新）
            while (_autoWalkPath.Count > 0 && _autoWalkPath[0] == User.CurrentLocation)
                _autoWalkPath.RemoveAt(0);

            if (_autoWalkPath.Count == 0)
            {
                Shared.Rendering.SilkVulkan.VulkanHost.WriteLog(
                    $"autowalk: no path ({User.CurrentLocation.X},{User.CurrentLocation.Y}) -> ({_autoWalkTarget.X},{_autoWalkTarget.Y})");
                CancelWalk();
                return;
            }

            Point next = _autoWalkPath[0];
            MirDirection direction = Functions.DirectionFromPoint(User.CurrentLocation, next);

            // 方向换算必须真的走到那一格（斜向在 45° 边界上有歧义）
            if (Functions.Move(User.CurrentLocation, direction) != next)
            {
                _autoWalkPath.Clear();
                return;
            }

            if (!CanMove(direction, 1))
            {
                _autoWalkPath.Clear();
                return;
            }

            // 等这一帧的移动节拍：与 PC 鼠标移动共用 GameScene.MoveFrame 门禁，
            // 否则会在两次 MoveFrame 之间插入一个 Standing 帧，形成一停一顿的碰撞感。
            if (GameScene.Game == null || !GameScene.Game.MoveFrame) return;

            const int Step = 1;
            User.AttemptAction(new ObjectAction(MirAction.Moving, direction, next, Step, MagicType.None));
        }

        /// <summary>
        /// 广度优先找一条最短路径（八方向，斜走只要求目标格可走，与 CanMove 一致）。
        ///
        /// 搜索范围限制在人物周围 AutoWalkSearchRadius 格内：地图动辄 600×600、1000×1000，
        /// 全图 BFS 在手机上太贵。所以这里不要求"一次算到终点"，而是在窗口内挑
        /// **离终点最近的那个可走格**做这一腿的目标：走完这一腿，ProcessAutoWalk 会再算下一腿，
        /// 于是远处目标也是"接力"过去的，每 400ms 重算一次，途中被怪挡了也能自动绕开。
        /// </summary>
        private void BuildAutoWalkPath()
        {
            _autoWalkPath.Clear();

            if (User == null) return;

            Point start = User.CurrentLocation;
            int minX = Math.Max(0, start.X - AutoWalkSearchRadius);
            int maxX = Math.Min(Width - 1, start.X + AutoWalkSearchRadius);
            int minY = Math.Max(0, start.Y - AutoWalkSearchRadius);
            int maxY = Math.Min(Height - 1, start.Y + AutoWalkSearchRadius);

            // 终点在窗口外时不要夹到窗口边上：夹过去的点常常正好是墙，
            // 于是"点了远处却纹丝不动"。这里仍然以真实终点算距离，只走到窗口内最靠前的可走格。
            Point goal = _autoWalkTarget;

            int w = maxX - minX + 1;
            int h = maxY - minY + 1;

            if (start.X < minX || start.X > maxX || start.Y < minY || start.Y > maxY) return;

            int total = w * h;
            int[] from = new int[total];
            for (int i = 0; i < total; i++) from[i] = -1;

            int startIndex = (start.Y - minY) * w + (start.X - minX);

            from[startIndex] = startIndex;

            Queue<int> queue = new Queue<int>(total / 4 + 16);
            queue.Enqueue(startIndex);

            // 窗口内"离真实终点最近的可走格"，就是这一腿要走到的位置
            int bestIndex = startIndex;
            int bestDist = CellDistanceSquared(start, goal);

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                int x = index % w + minX;
                int y = index / w + minY;

                for (int d = 0; d < 8; d++)
                {
                    MirDirection dir = (MirDirection)d;
                    Point p = Functions.Move(new Point(x, y), dir);

                    if (p.X < minX || p.X > maxX || p.Y < minY || p.Y > maxY) continue;

                    int ni = (p.Y - minY) * w + (p.X - minX);
                    if (from[ni] != -1) continue;

                    if (Cells[p.X, p.Y].Blocking()) continue;

                    from[ni] = index;

                    int dist = CellDistanceSquared(p, goal);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestIndex = ni;
                    }

                    if (dist == 0)
                    {
                        // 已经摸到终点格，不必再搜
                        queue.Clear();
                        break;
                    }

                    queue.Enqueue(ni);
                }
            }

        
            if (bestIndex == startIndex)
            {
                // 窗口内没有任何一格比脚下更靠近终点：真的走不过去了（被围住/隔着水）
                Shared.Rendering.SilkVulkan.VulkanHost.WriteLog(
                    $"autowalk: stuck at ({start.X},{start.Y}) -> ({goal.X},{goal.Y})");
                CancelWalk();
                return;
            }

            // 回溯，去掉起点
            int cursor = bestIndex;
            List<Point> reversed = new List<Point>();

            while (cursor != startIndex && cursor >= 0)
            {
                reversed.Add(new Point(cursor % w + minX, cursor / w + minY));
                cursor = from[cursor];
            }

            for (int i = reversed.Count - 1; i >= 0; i--)
                _autoWalkPath.Add(reversed[i]);
        }

        private static int CellDistanceSquared(Point a, Point b)
        {
            int dx = a.X - b.X;
            int dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }
    }
}
