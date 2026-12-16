using System;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Insurance;
using HarmonyLib;
using UnityEngine;

namespace LiveGearPreview
{
    internal static class Patches
    {
        internal static void Install(Harmony harmony)
        {
            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(InventoryScreen), "Awake"),
                postfix: "OnInventoryScreenAwake");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(InventoryScreen), "Close"),
                postfix: "OnInventoryScreenClose");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(ScavengerInventoryScreen), "Close"),
                postfix: "OnScavengerInventoryScreenClose");

            MethodInfo equipmentTabShow = AccessTools.DeclaredMethod(
                typeof(EquipmentTab),
                "Show",
                new[]
                {
                    typeof(ItemContext),
                    typeof(InventoryEquipment),
                    typeof(InventoryController),
                    typeof(SkillManager),
                    typeof(InsuranceCompany),
                    typeof(bool)
                });
            PatchRequired(harmony, equipmentTabShow, prefix: "BeforeEquipmentTabShow", postfix: "OnEquipmentTabShow");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(EquipmentTab), "Hide"),
                postfix: "OnEquipmentTabHide");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(GameWorld), "Dispose"),
                prefix: "OnGameWorldDispose");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(SlotView), "SetupItemView", new[] { typeof(Item) }),
                postfix: "OnSlotViewSetupItemView");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(SlotView), "ScaleItem", new[] { typeof(Vector2) }),
                prefix: "OnSlotViewScaleItem");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(SlotView), "SetSlotBackImage", new[] { typeof(Sprite) }),
                postfix: "OnSlotViewSetSlotBackImage");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(GridItemView), "OnRefreshItem", new[] { typeof(RefreshItemEventArgs) }),
                postfix: "OnGridItemViewRefreshItem");

            PatchRequired(
                harmony,
                AccessTools.DeclaredMethod(typeof(ItemView), "set_ItemRotation", new[] { typeof(ItemRotation) }),
                postfix: "OnItemViewSetRotation");
        }

        private static void PatchRequired(Harmony harmony, MethodInfo target, string prefix = null, string postfix = null)
        {
            if (target == null)
                throw new MissingMethodException("Required Harmony target method was not found.");

            HarmonyMethod pre = prefix != null ? new HarmonyMethod(typeof(Patches), prefix) : null;
            HarmonyMethod post = postfix != null ? new HarmonyMethod(typeof(Patches), postfix) : null;
            harmony.Patch(target, prefix: pre, postfix: post);
        }

        private static void OnInventoryScreenAwake(InventoryScreen __instance)
        {
            try
            {
                Plugin.CaptureTemplate(__instance);
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnInventoryScreenAwake failed: " + ex);
            }
        }

        private static void OnInventoryScreenClose(InventoryScreen __instance)
        {
            try
            {
                if (__instance != null)
                {
                    bool inRaid = ReflectionCache.IsInventoryInRaid(__instance);
                    Plugin.CleanupForItemsPanel(__instance._itemsPanel, inRaid, false);
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnInventoryScreenClose failed: " + ex);
            }
        }

        private static void OnScavengerInventoryScreenClose(ScavengerInventoryScreen __instance)
        {
            try
            {
                if (__instance != null)
                    Plugin.CleanupForItemsPanel(__instance._itemsPanel, false, true);
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnScavengerInventoryScreenClose failed: " + ex);
            }
        }

        [HarmonyBefore("itsripper.dualwield.dualholster")]
        private static void BeforeEquipmentTabShow(EquipmentTab __instance, InventoryEquipment __1)
        {
            try
            {
                GearModelController controller = __instance.GetComponent<GearModelController>();
                if (controller != null) controller.BeforeEquipmentShow(__1);
            }
            catch (Exception ex)
            {
                Plugin.LogError("BeforeEquipmentTabShow failed: " + ex);
            }
        }

        [HarmonyAfter("itsripper.dualwield.dualholster")]
        private static void OnEquipmentTabShow(EquipmentTab __instance)
        {
            try
            {
                if (__instance == null) return;

                ItemsPanel panel = __instance.GetComponentInParent<ItemsPanel>();
                if (panel == null || __instance != panel._equipmentPanel) return;

                if (ReflectionCache.GetItemsPanelTab(panel) != ItemsPanel.EItemsTab.Gear)
                {
                    Plugin.HideForEquipmentTab(__instance);
                    return;
                }

                InventoryScreen invScreen = panel.GetComponentInParent<InventoryScreen>();
                if (invScreen != null)
                {
                    bool inRaid = ReflectionCache.IsInventoryInRaid(invScreen);
                    Plugin.ShowGearModel(panel, __instance, inRaid, false);
                    return;
                }

                ScavengerInventoryScreen scavScreen = panel.GetComponentInParent<ScavengerInventoryScreen>();
                if (scavScreen != null)
                {
                    Plugin.ShowGearModel(panel, __instance, false, true);
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnEquipmentTabShow failed: " + ex);
            }
        }

        private static void OnEquipmentTabHide(EquipmentTab __instance)
        {
            try
            {
                Plugin.HideForEquipmentTab(__instance);
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnEquipmentTabHide failed: " + ex);
            }
        }

        private static void OnGameWorldDispose(GameWorld __instance)
        {
            try
            {
                if (__instance == null || __instance is HideoutGameWorld)
                    return;

                Plugin.CleanupRaidControllers();
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnGameWorldDispose failed: " + ex);
            }
        }

        private static void OnSlotViewSetupItemView(SlotView __instance)
        {
            try
            {
                if (__instance != null && SlotLayoutManager.IsSlotViewRotated(__instance))
                {
                    SlotLayoutManager.ApplyItemViewRotation(__instance, true);
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnSlotViewSetupItemView failed: " + ex);
            }
        }

        private static void OnSlotViewScaleItem(SlotView __instance, ref Vector2 size)
        {
            try
            {
                if (__instance != null && SlotLayoutManager.IsSlotViewRotated(__instance))
                {
                    size = new Vector2(size.y, size.x);
                    SlotLayoutManager.ApplyItemViewRotation(__instance, true);
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnSlotViewScaleItem failed: " + ex);
            }
        }

        private static void OnSlotViewSetSlotBackImage(SlotView __instance)
        {
            try
            {
                if (__instance != null && SlotLayoutManager.IsSlotViewCustom(__instance))
                {
                    SlotLayoutManager.ApplyBackImageTransform(__instance, true, SlotLayoutManager.IsSlotViewRotated(__instance));
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnSlotViewSetSlotBackImage failed: " + ex);
            }
        }

        private static void OnGridItemViewRefreshItem(GridItemView __instance)
        {
            try
            {
                if (__instance == null) return;
                SlotView slotView = __instance.Container as SlotView;
                if (slotView != null && SlotLayoutManager.IsSlotViewRotated(slotView))
                {
                    if (__instance.ItemRotation != ItemRotation.Vertical)
                        __instance.ItemRotation = ItemRotation.Vertical;
                    else if (__instance.MainImage != null)
                        __instance.MainImage.transform.localRotation = SlotLayoutManager.GetVerticalRotationQuaternion();
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnGridItemViewRefreshItem failed: " + ex);
            }
        }

        private static void OnItemViewSetRotation(ItemView __instance)
        {
            try
            {
                if (__instance == null || __instance.MainImage == null)
                    return;

                SlotView slotView = __instance.Container as SlotView;
                if (slotView != null &&
                    SlotLayoutManager.IsSlotViewRotated(slotView) &&
                    __instance.ItemRotation == ItemRotation.Vertical)
                {
                    __instance.MainImage.transform.localRotation = SlotLayoutManager.GetVerticalRotationQuaternion();
                }
            }
            catch (Exception ex)
            {
                Plugin.LogError("OnItemViewSetRotation failed: " + ex);
            }
        }
    }
}
