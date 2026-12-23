using System;
using System.Collections.Generic;
using UnityEngine;
using Task = Il2CppSystem.Threading.Tasks.Task;

namespace LiveGearPreview
{
    internal sealed class PreviewRuntime : MonoBehaviour
    {
        public PreviewRuntime(IntPtr pointer) : base(pointer) { }

        internal Plugin Owner;

        // EFT tasks live in IL2CPP. Process completions on Unity's thread even after a tab is disabled.
        private static readonly List<(Task Task, Action Complete)> Pending = new();

        internal static void Watch(Task task, Action complete)
        {
            Pending.Add((task, complete));
        }

        private void Update()
        {
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                var operation = Pending[i];
                if (!operation.Task.IsCompleted) continue;
                Pending.RemoveAt(i);
                try { operation.Complete(); }
                catch (Exception ex) { Plugin.LogError("Preview task completion failed: " + ex); }
            }
            if (Owner != null) Owner.Update();
            else if (Pending.Count == 0) Destroy(this);
        }
    }
}
