using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace RTLC.AmINima.RussianTranslation
{
    // Ink uses a literal dot followed by invisible choices to hand control
    // over to the interactive room. A save can retain StoryOn=true at this
    // point. Loading must not expose the dot as a dialogue or choose an
    // invisible exit via BasicInkExample.safeRefresh().
    internal static class ExplorationSavePatches
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static object ReadMember(object instance, string name)
        {
            if (instance == null) return null;
            Type type = instance.GetType();
            FieldInfo field = type.GetField(name, Members);
            if (field != null) return field.GetValue(instance);
            PropertyInfo property = type.GetProperty(name, Members);
            return property == null ? null : property.GetValue(instance, null);
        }

        internal static bool IsHiddenBedroomState(string lastText, bool canContinue, IEnumerable choices)
        {
            if (lastText == null || lastText.Trim() != "." || canContinue || choices == null)
                return false;
            int count = 0;
            foreach (object choice in choices)
            {
                string text = ReadMember(choice, "text") as string;
                object target = ReadMember(choice, "targetPath");
                if (!string.IsNullOrWhiteSpace(text) || target == null ||
                    !target.ToString().StartsWith("exploreBedroom.0.c-", StringComparison.Ordinal))
                    return false;
                count++;
            }
            return count > 0;
        }

        private static bool IsHiddenBedroomState(object instance)
        {
            object story = ReadMember(instance, "story");
            object canContinue = ReadMember(story, "canContinue");
            return canContinue is bool && IsHiddenBedroomState(
                ReadMember(instance, "lastText") as string, (bool)canContinue,
                ReadMember(story, "currentChoices") as IEnumerable);
        }

        public static void RefreshViewPrefix(object __instance, bool __0, out bool __state)
        {
            __state = !__0 && IsHiddenBedroomState(__instance);
            if (__state)
                __instance.GetType().GetField("on", Members).SetValue(__instance, false);
        }

        public static void RefreshViewPostfix(object __instance, bool __state)
        {
            if (!__state || !IsHiddenBedroomState(__instance)) return;
            RestoreRoomControls(__instance);
            Plugin.Log.LogInfo("Restored bedroom exploration after loading a hidden Ink placeholder; room choices preserved.");
        }

        public static bool SafeRefreshPrefix(object __instance)
        {
            if (!IsHiddenBedroomState(__instance)) return true;
            RestoreRoomControls(__instance);
            return false;
        }

        private static void RestoreRoomControls(object instance)
        {
            Type type = instance.GetType();
            type.GetField("on", Members).SetValue(instance, false);
            type.GetField("isOpen", Members).SetValue(instance, false);
            type.GetMethod("RemoveChildren", Members).Invoke(instance, null);
            object nima = ReadMember(instance, "nima");
            if (nima != null) nima.GetType().GetMethod("show", Members)?.Invoke(nima, null);
            SetActive(ReadMember(instance, "fusionWall"), true);
            SetActive(ReadMember(instance, "dialogueArrowContainer"), true);
            SetActive(ReadMember(instance, "choicesContainer"), false);
            SetActive(ReadMember(instance, "fullscreenNextButton"), false);
            Component animator = ReadMember(instance, "dialogueAnimation") as Component;
            if (animator != null) animator.gameObject.SetActive(false);
            Button[] buttons = ReadMember(instance, "nextButtons") as Button[];
            if (buttons != null)
                foreach (Button button in buttons)
                    if (button != null) button.gameObject.SetActive(false);
        }

        private static void SetActive(object value, bool active)
        {
            GameObject go = value as GameObject;
            if (go != null) go.SetActive(active);
        }
    }
}
