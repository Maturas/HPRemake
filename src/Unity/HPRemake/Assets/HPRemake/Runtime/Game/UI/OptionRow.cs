using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// A console-style settings row "Label ‹ Value ›": focusable, gamepad/keyboard navigable (up/down moves focus,
    /// left/right changes the value, Submit/click steps forward). Built in code; no UXML.
    /// </summary>
    public sealed class OptionRow : VisualElement
    {
        readonly Label _label, _value;
        readonly Func<string> _display;
        readonly Action<int> _step;
        public string Key { get; }

        static readonly Color Normal = new Color(0.12f, 0.12f, 0.15f, 0.92f);
        static readonly Color Focused = new Color(0.32f, 0.26f, 0.12f, 0.95f);

        public OptionRow(string label, Func<string> display, Action<int> step, string tooltip = null)
        {
            Key = label;
            _display = display;
            _step = step;
            focusable = true;
            tabIndex = 0;
            this.tooltip = tooltip;
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.minHeight = 30;
            style.paddingLeft = 10;
            style.paddingRight = 10;
            style.marginBottom = 2;
            style.backgroundColor = Normal;
            _label = new Label(label) { style = { flexGrow = 1, color = Color.white, fontSize = 15 } };
            Add(_label);
            if (step != null)
            {
                var left = new Label("‹") { style = { color = new Color(1, 0.85f, 0.4f), fontSize = 18, marginRight = 6 } };
                left.RegisterCallback<ClickEvent>(e => { Step(-1); e.StopPropagation(); });
                Add(left);
            }
            _value = new Label { style = { minWidth = 230, unityTextAlign = TextAnchor.MiddleCenter, color = new Color(1, 0.92f, 0.6f), fontSize = 15 } };
            Add(_value);
            if (step != null)
            {
                var right = new Label("›") { style = { color = new Color(1, 0.85f, 0.4f), fontSize = 18, marginLeft = 6 } };
                right.RegisterCallback<ClickEvent>(e => { Step(+1); e.StopPropagation(); });
                Add(right);
            }
            RegisterCallback<FocusInEvent>(_ => style.backgroundColor = Focused);
            RegisterCallback<FocusOutEvent>(_ => style.backgroundColor = Normal);
            RegisterCallback<NavigationMoveEvent>(OnMove);
            RegisterCallback<NavigationSubmitEvent>(e => { Step(+1); e.StopPropagation(); });
            RegisterCallback<ClickEvent>(e => { Focus(); Step(+1); });
            Refresh();
        }

        void OnMove(NavigationMoveEvent e)
        {
            if (e.direction != NavigationMoveEvent.Direction.Left && e.direction != NavigationMoveEvent.Direction.Right) return;
            Step(e.direction == NavigationMoveEvent.Direction.Right ? 1 : -1);
            e.StopPropagation();
            focusController?.IgnoreEvent(e);
        }

        public void Step(int dir)
        {
            _step?.Invoke(dir);
            Refresh();
        }

        public void Refresh() => _value.text = _display?.Invoke() ?? "";
        public string ValueText => _value.text;
    }

    /// <summary>Cycling helpers for <see cref="OptionRow"/>.</summary>
    public static class Cycle
    {
        public static int Index(int i, int dir, int count) => ((i + dir) % count + count) % count;

        public static T Enum<T>(T v, int dir) where T : struct, System.Enum
        {
            var all = (T[])System.Enum.GetValues(typeof(T));
            int i = Array.IndexOf(all, v);
            return all[Index(i, dir, all.Length)];
        }

        /// <summary>Next value of a list of steps (nearest current value first).</summary>
        public static float Step(float v, int dir, float[] steps)
        {
            int best = 0;
            for (int i = 1; i < steps.Length; i++) if (Mathf.Abs(steps[i] - v) < Mathf.Abs(steps[best] - v)) best = i;
            return steps[Mathf.Clamp(best + dir, 0, steps.Length - 1)];
        }
    }
}
