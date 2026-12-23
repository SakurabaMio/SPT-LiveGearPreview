using System.Collections.Generic;
using System.Reflection;
using Diz.Binding;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;

namespace LiveGearPreview
{
    internal static class ReflectionCache
    {
        internal static FieldInfo InventoryScreenControllerField;
        internal static FieldInfo ItemsPanelCurrentTabField;
        internal static FieldInfo ItemsPanelInventoryControllerField;
        internal static FieldInfo ItemsPanelInventoryField;
        internal static FieldInfo ItemsPanelProfileField;
        internal static FieldInfo ItemsPanelSessionField;
        internal static FieldInfo ItemsPanelWasClosedField;
        internal static FieldInfo EquipmentTabEquipmentField;
        internal static FieldInfo EquipmentTabInventoryControllerField;
        internal static FieldInfo EquipmentTabSlotViewsField;
        internal static FieldInfo SlotViewItemViewField;
        internal static FieldInfo PlayerModelViewLoaderField;
        internal static FieldInfo PlayerBodyItemInHandsField;
        internal static FieldInfo MenuPlayerPoserWeaponAnimatorField;
        internal static FieldInfo MenuPlayerPoserAnimateField;

        internal static bool Initialize(BepInEx.Logging.ManualLogSource logger)
        {
            InventoryScreenControllerField = AccessTools.Field(typeof(InventoryScreen), "ScreenController");
            ItemsPanelCurrentTabField = AccessTools.Field(typeof(ItemsPanel), "_currentTab");
            ItemsPanelInventoryControllerField = AccessTools.Field(typeof(ItemsPanel), "_inventoryController");
            ItemsPanelInventoryField = AccessTools.Field(typeof(ItemsPanel), "_inventory");
            ItemsPanelProfileField = AccessTools.Field(typeof(ItemsPanel), "_profile");
            ItemsPanelSessionField = AccessTools.Field(typeof(ItemsPanel), "_session");
            ItemsPanelWasClosedField = AccessTools.Field(typeof(ItemsPanel), "_wasClosed");
            EquipmentTabEquipmentField = AccessTools.Field(typeof(EquipmentTab), "_equipment");
            EquipmentTabInventoryControllerField = AccessTools.Field(typeof(EquipmentTab), "_inventoryController");
            EquipmentTabSlotViewsField = AccessTools.Field(typeof(EquipmentTab), "_slotViews");
            SlotViewItemViewField = AccessTools.Field(typeof(SlotView), "ItemView");
            PlayerModelViewLoaderField = AccessTools.Field(typeof(PlayerModelView), "_playerModelLoader");
            PlayerBodyItemInHandsField = AccessTools.Field(typeof(PlayerBody), "_itemInHands");
            MenuPlayerPoserWeaponAnimatorField = AccessTools.Field(typeof(MenuPlayerPoser), "_weaponAnimator");
            MenuPlayerPoserAnimateField = AccessTools.Field(typeof(MenuPlayerPoser), "_animate");

            if (InventoryScreenControllerField == null ||
                ItemsPanelCurrentTabField == null ||
                ItemsPanelInventoryControllerField == null ||
                ItemsPanelInventoryField == null ||
                ItemsPanelProfileField == null ||
                ItemsPanelSessionField == null ||
                ItemsPanelWasClosedField == null ||
                EquipmentTabEquipmentField == null ||
                EquipmentTabInventoryControllerField == null ||
                EquipmentTabSlotViewsField == null ||
                SlotViewItemViewField == null ||
                PlayerModelViewLoaderField == null ||
                PlayerBodyItemInHandsField == null ||
                MenuPlayerPoserWeaponAnimatorField == null ||
                MenuPlayerPoserAnimateField == null)
            {
                if (logger != null)
                    logger.LogError("One or more required EFT UI fields could not be resolved. Plugin disabled.");
                return false;
            }

            return true;
        }

        internal static bool IsInventoryInRaid(InventoryScreen screen)
        {
            if (screen == null || InventoryScreenControllerField == null) return false;
            InventoryScreen.InventoryScreenController controller =
                InventoryScreenControllerField.GetValue(screen) as InventoryScreen.InventoryScreenController;
            return controller != null && controller.InRaid;
        }

        internal static ItemsPanel.EItemsTab GetItemsPanelTab(ItemsPanel panel)
        {
            return (ItemsPanel.EItemsTab)ItemsPanelCurrentTabField.GetValue(panel);
        }

        internal static InventoryController GetItemsPanelController(ItemsPanel panel)
        {
            return ItemsPanelInventoryControllerField.GetValue(panel) as InventoryController;
        }

        internal static Profile GetItemsPanelProfile(ItemsPanel panel)
        {
            return ItemsPanelProfileField.GetValue(panel) as Profile;
        }

        internal static IEftSession GetItemsPanelSession(ItemsPanel panel)
        {
            return ItemsPanelSessionField.GetValue(panel) as IEftSession;
        }

        internal static InventoryEquipment GetEquipmentTabEquipment(EquipmentTab tab)
        {
            return EquipmentTabEquipmentField.GetValue(tab) as InventoryEquipment;
        }

        internal static Dictionary<EquipmentSlot, SlotView> GetEquipmentTabSlotViews(EquipmentTab tab)
        {
            if (tab == null || EquipmentTabSlotViewsField == null) return null;
            return EquipmentTabSlotViewsField.GetValue(tab) as Dictionary<EquipmentSlot, SlotView>;
        }

        internal static ItemView GetSlotViewItemView(SlotView view)
        {
            if (view == null || SlotViewItemViewField == null) return null;
            return SlotViewItemViewField.GetValue(view) as ItemView;
        }

        internal static PlayerModelLoader GetPlayerModelLoader(PlayerModelView view)
        {
            return PlayerModelViewLoaderField.GetValue(view) as PlayerModelLoader;
        }

        internal static BindableState<Item> GetPlayerBodyItemInHands(PlayerBody body)
        {
            return PlayerBodyItemInHandsField.GetValue(body) as BindableState<Item>;
        }

        internal static void ClearMenuPlayerPoserWeaponAnimator(MenuPlayerPoser poser)
        {
            if (poser != null && MenuPlayerPoserWeaponAnimatorField != null)
                MenuPlayerPoserWeaponAnimatorField.SetValue(poser, null);
        }

        internal static void SetMenuPlayerPoserAnimate(MenuPlayerPoser poser, bool animate)
        {
            if (poser != null && MenuPlayerPoserAnimateField != null)
                MenuPlayerPoserAnimateField.SetValue(poser, animate);
        }
    }
}
