using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PristonTale.Assets;
using PristonTale.Contracts.Characters;
using PristonTale.Contracts.Texts;
using PristonTale.Engine3D.Equipment;
using PristonTale.Gameplay.UI;
using PristonTale.Gameplay.UI.Inventory;
using PristonTale.Gameplay.World.Remote;
using PristonTale.Persistence.Abstractions.Characters;
using PristonTale.Persistence.Abstractions.WorldData;
using PristonTale.Protocol.Binary;
using PristonTale.Protocol.Packets;
using PristonTale.Simulation.Characters;
using PristonTale.Simulation.Items;
using PristonTale.Simulation.Items.Mixing;

namespace PristonTale.Tests;

internal static class CostumeTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("costumes take the costume slot by family and ordinal; the real armours stay armours", ClassificationAsync);
        yield return ("costumes keep the armour and robe classes and ask their wearer's gender", RestrictionsAsync);
        yield return ("a costume is worn over the armour, never in its slot, and its roll adds to the armour's", WearAsync);
        yield return ("the costume page shows the worn costume or the armour, and the choice is saved", ShownAsync);
        yield return ("a costume saved in the armour slot before the costume slot is worn in it after a relog", SaveAsync);
        yield return ("a worn costume draws its body over the armour's for each class row", LooksAsync);
        yield return ("the roster and the player description carry the worn costume", WireAsync);
        yield return ("the costume page covers the hand and armour slots with the costume slot", InventoryPageAsync);
        yield return ("the centered mobile costume page sends commands accepted by the shared inventory rules", MobilePageAsync);
    }

    private static ItemDefinition Def(string key) => WorldDataFactory.ToItemDefinition(ItemRecords.Blank(key));

    private static Task ClassificationAsync()
    {
        foreach (var key in new[] { "CA547", "CA648", "CA131", "CA101", "DA131", "DA148", "DA165", "DA231", "DA265" })
        {
            Assert.True(ItemEquipmentMetadata.TryGet(key, out var kind, out var slot) && kind == ItemKind.Costume && slot == EquipmentSlot.Costume,
                $"{key} is not a costume");
        }

        foreach (var key in new[] { "DA129", "DA130", "DA171", "DA176", "DA182", "DA301", "DA230", "DA282" })
        {
            Assert.True(ItemEquipmentMetadata.TryGet(key, out var kind, out var slot) && kind == ItemKind.Armor && slot == EquipmentSlot.Armor,
                $"the armour {key} became a costume");
        }

        Assert.True(Def("CA547").EquipSlot == EquipmentSlot.Costume && Def("DA108").EquipSlot == EquipmentSlot.Armor,
            "a loaded item lost its slot");
        Assert.True(!MixingWork.Mixable(new ItemInstance(Def("CA547"))) && MixingWork.Mixable(new ItemInstance(Def("DA131"))),
            "a premium costume was mixed, or a costume armour no longer is");
        return Task.CompletedTask;
    }

    private static Task RestrictionsAsync()
    {
        static bool Wears(string key, PlayerClass playerClass) => (ItemClassRestrictions.AllowedJobs(key) & (uint)JobBits.Of(playerClass)) != 0;

        Assert.True(Wears("DA156", PlayerClass.Fighter) && !Wears("DA156", PlayerClass.Archer) && !Wears("DA156", PlayerClass.Magician)
            && Wears("DA157", PlayerClass.Archer) && !Wears("DA157", PlayerClass.Fighter),
            "the tuxedo and the wedding dress ask the wrong gender");
        Assert.True(Wears("DA256", PlayerClass.Magician) && !Wears("DA256", PlayerClass.Priestess) && Wears("DA265", PlayerClass.Priestess),
            "the robe costumes ask the wrong gender");
        Assert.True(Wears("CA547", PlayerClass.Mechanician) && !Wears("CA547", PlayerClass.Archer) && !Wears("CA547", PlayerClass.Magician)
            && Wears("CA648", PlayerClass.Priestess) && !Wears("CA648", PlayerClass.Shaman) && !Wears("CA648", PlayerClass.Atalanta),
            "Hopy and Cupy ask the wrong gender or class");
        Assert.True(Wears("CA507", PlayerClass.Knight) && !Wears("CA508", PlayerClass.Knight) && Wears("CA131", PlayerClass.Pikeman)
            && !Wears("CA133", PlayerClass.Pikeman) && Wears("CA101", PlayerClass.Archer) && Wears("CA101", PlayerClass.Fighter)
            && Wears("CA232", PlayerClass.Magician) && !Wears("CA232", PlayerClass.Priestess) && Wears("CA234", PlayerClass.Priestess)
            && !Wears("CA234", PlayerClass.Shaman),
            "the premium costumes ask the wrong gender");
        Assert.True(Wears("DA131", PlayerClass.Fighter) && !Wears("DA131", PlayerClass.Archer) && Wears("DA133", PlayerClass.Archer)
            && Wears("DA147", PlayerClass.Archer) && Wears("DA147", PlayerClass.Fighter),
            "the original costume genders changed");
        return Task.CompletedTask;
    }

    private static Task WearAsync()
    {
        var character = new CharacterClassRegistry().CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
        var armour = new ItemInstance(Def("DA108"));
        armour.Roll = armour.Roll with { Defence = 100, AddLife = 20 };
        var costume = new ItemInstance(Def("DA131"));
        costume.Roll = costume.Roll with { Defence = 30, Absorb = 2, AddLife = 15 };
        character.Equip(EquipmentSlot.Armor, armour);
        var dressed = character.Derived;
        var totals = character.EquipmentTotals;
        Assert.True(!character.CanEquip(EquipmentSlot.Armor, costume) && !character.CanEquip(EquipmentSlot.Costume, armour),
            "a costume fits the armour slot or an armour the costume slot");

        Assert.True(character.Inventory.TryPlaceFirstFree(costume), "the costume did not fit the bag");
        var wear = new InventoryCommand(Guid.NewGuid(), character.InventoryRevision, InventoryAction.Equip, costume.InstanceId, 0, 0, EquipmentSlot.Costume);
        Assert.True(InventoryCommands.Apply(character, wear) && character.GetEquipped(EquipmentSlot.Costume)?.InstanceId == costume.InstanceId
            && character.GetEquipped(EquipmentSlot.Armor) == armour, "the costume was not worn over the armour");
        Assert.True(character.EquipmentTotals.Defence == totals.Defence + 30 && character.Derived.Defence > dressed.Defence
            && character.Derived.MaxLife == dressed.MaxLife + 15, "the costume's roll did not add to the armour's");

        var show = new InventoryCommand(Guid.NewGuid(), character.InventoryRevision, InventoryAction.ShowCostume, Guid.Empty, 1, 0, default);
        var added = character.Derived;
        Assert.True(InventoryCommands.Apply(character, show) && character.CostumeShown && character.Derived == added,
            "showing the costume changed its roll");

        var takeOff = new InventoryCommand(Guid.NewGuid(), character.InventoryRevision, InventoryAction.Unequip, costume.InstanceId, 0, 0, EquipmentSlot.Costume);
        Assert.True(InventoryCommands.Apply(character, takeOff) && character.Derived == dressed && character.GetEquipped(EquipmentSlot.Costume) is null,
            "taking the costume off kept its roll");
        return Task.CompletedTask;
    }

    private static Task ShownAsync()
    {
        var classes = new CharacterClassRegistry();
        var catalog = new ItemCatalog([Def("DA108"), Def("DA131")]);
        var character = classes.CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
        character.Equip(EquipmentSlot.Costume, new ItemInstance(catalog.Get(ItemCodes.Parse("DA131"))));
        Assert.True(!character.CostumeShown && !character.TryShowCostume(false) && character.TryShowCostume(true) && character.CostumeShown,
            "the costume page did not switch once");
        var clone = character.CloneForInventoryOperation();
        Assert.True(clone.CostumeShown && clone.TryShowCostume(false), "a candidate lost the shown costume");
        character.CommitInventoryOperation(clone);
        Assert.True(!character.CostumeShown, "a committed candidate kept the shown costume");
        Assert.True(InventoryCommands.Apply(character, new InventoryCommand(Guid.NewGuid(), character.InventoryRevision, InventoryAction.ShowCostume,
            Guid.Empty, 1, 0, default)) && !InventoryCommands.Apply(character, new InventoryCommand(Guid.NewGuid(), character.InventoryRevision,
            InventoryAction.ShowCostume, Guid.Empty, 2, 0, default)), "the show command took a wrong page");

        var record = CharacterRecordFactory.Capture(CharacterRecordFactory.NewStarter(classes, 1, "Wardrobe", 0, PlayerClass.Fighter, 3),
            character, 3, System.Numerics.Vector3.Zero).Encode();
        var restored = classes.CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
        CharacterStateCodec.Restore(restored, record, catalog);
        Assert.True(restored.CostumeShown && OwnerState.Capture(restored).CostumeShown, "the shown costume did not survive a relog");
        return Task.CompletedTask;
    }

    private static Task SaveAsync()
    {
        var classes = new CharacterClassRegistry();
        var catalog = new ItemCatalog([Def("DA108"), Def("DA131")]);
        var character = classes.CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
        character.Equip(EquipmentSlot.Armor, new ItemInstance(catalog.Get(ItemCodes.Parse("DA108"))));
        character.Equip(EquipmentSlot.Costume, new ItemInstance(catalog.Get(ItemCodes.Parse("DA131"))));
        var record = CharacterRecordFactory.Capture(CharacterRecordFactory.NewStarter(classes, 1, "Wardrobe", 0, PlayerClass.Fighter, 3),
            character, 3, System.Numerics.Vector3.Zero).Encode();
        var restored = classes.CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
        CharacterStateCodec.Restore(restored, record, catalog);
        Assert.True(restored.GetEquipped(EquipmentSlot.Armor)?.Definition.CatalogKey == "DA108"
            && restored.GetEquipped(EquipmentSlot.Costume)?.Definition.CatalogKey == "DA131", "the costume and the armour did not survive a relog");

        var wornAsArmour = classes.CreatePlayer(PlayerClass.Fighter, "Legacy", 50);
        wornAsArmour.Equip(EquipmentSlot.Costume, new ItemInstance(catalog.Get(ItemCodes.Parse("DA131"))));
        var legacy = CharacterRecordFactory.Capture(CharacterRecordFactory.NewStarter(classes, 1, "Legacy", 0, PlayerClass.Fighter, 3),
            wornAsArmour, 3, System.Numerics.Vector3.Zero).Encode();
        Assert.True(legacy.Equipment.Value.Contains("\"Costume\"", StringComparison.Ordinal), "the costume slot is not saved by name");
        legacy = legacy with { Equipment = new JsonText(legacy.Equipment.Value.Replace("\"Costume\"", "\"Armor\"", StringComparison.Ordinal)) };
        var migrated = classes.CreatePlayer(PlayerClass.Fighter, "Legacy", 50);
        CharacterStateCodec.Restore(migrated, legacy, catalog);
        Assert.True(migrated.GetEquipped(EquipmentSlot.Costume)?.Definition.CatalogKey == "DA131" && migrated.GetEquipped(EquipmentSlot.Armor) is null
            && migrated.CostumeShown, "a costume saved in the armour slot was not worn, shown, in the costume slot");
        return Task.CompletedTask;
    }

    private static Task LooksAsync()
    {
        var classes = new CharacterClassRegistry();
        string Body(PlayerClass playerClass, string armour, string costume)
        {
            var definition = classes.Get(playerClass).Definition;
            return EquipmentVisuals.Apply(definition.DefaultVisuals, armour, "", "", false, definition.MotionJobMask, costume).Body.InxExtensionPath;
        }

        Assert.True(Body(PlayerClass.Mechanician, "DA108", "DA156").EndsWith("/Ca013.inx", StringComparison.Ordinal)
            && Body(PlayerClass.Archer, "DA108", "DA157").EndsWith("/Cd013.inx", StringComparison.Ordinal)
            && Body(PlayerClass.Magician, "DA208", "DA258").EndsWith("/Cmd014.inx", StringComparison.Ordinal)
            && Body(PlayerClass.Priestess, "", "CA648").EndsWith("/Cmc040.inx", StringComparison.Ordinal)
            && Body(PlayerClass.Fighter, "", "DA164").EndsWith("/Cb029.inx", StringComparison.Ordinal),
            "a costume drew another body");
        Assert.True(Body(PlayerClass.Mechanician, "DA108", "CA131") == Body(PlayerClass.Mechanician, "DA108", "")
            && Body(PlayerClass.Mechanician, "DA108", "").EndsWith("/A008.inx", StringComparison.Ordinal),
            "a costume without a body did not keep the armour's");

        if (AssetFiles.FindAssetsRoot() is { } root)
        {
            foreach (var row in EquipmentVisualTables.Armors)
            {
                foreach (var body in row[^5..])
                {
                    Assert.True(AssetFiles.ResolveFile(root, "char/tmABCD/" + body) is not null, $"the costume body {body} is missing");
                }
            }
        }

        return Task.CompletedTask;
    }

    private static Task WireAsync()
    {
        var costume = ItemCodes.Parse("CA547");
        var entry = new CharacterListEntry("Wardrobe", PlayerClass.Fighter, 50, 0, 0, 0, 0, ItemCodes.Parse("DA108"), 0, true, "Clan", costume);
        var roster = new byte[CharacterListPacket.MaxSize];
        var listed = CharacterListPacket.Read(roster.AsSpan(0, new CharacterListPacket([entry]).Write(roster))).Characters[0];
        Assert.True(listed.CostumeCode == costume && listed.ClanName == "Clan", "the roster lost the costume or the clan");

        var looks = new DescribedPlayer(PlayerClass.Fighter, 0, 0, 0, "", 0, ItemCodes.Parse("DA108"), 0, true, false, 0, 0)
        {
            ClanId = 7, ClanName = "Clan", ClanMark = 2, Costume = costume
        };
        var wire = new byte[EntityDescriptionPacket.MaximumSize];
        var described = EntityDescriptionPacket.Read(wire.AsSpan(0, new EntityDescriptionPacket(42, 1, Contracts.World.EntityKind.Player, 50, 3, 1f,
            "Wardrobe", "", looks).Write(wire))).Player;
        Assert.True(described?.Costume == costume && described.ClanName == "Clan" && described.ClanMark == 2, "the description lost the costume or the clan");

        var status = new OwnerStatusPacket(50, 0, 0, 1, 0, 100, 100, 100, 100, 100, 100, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1f, 4, 1, 1, 0, 0, 1, 1, true);
        var owner = new byte[OwnerStatusPacket.Size];
        var read = OwnerStatusPacket.Read(owner.AsSpan(0, status.Write(owner)));
        Assert.True(read.CostumeShown && read.WeaponSet == 1 && read.BagPage == 1, "the owner status lost the shown costume");
        return Task.CompletedTask;
    }

    private static Task MobilePageAsync()
    {
        foreach (var size in new[] { new Point(2400, 1080), new Point(1080, 2400), new Point(1280, 720) })
        {
            var layout = HudLayout.Create(size.X, size.Y, mobile: true);
            var origin = HudInventoryLayout.PanelOrigin(layout);
            var character = new CharacterClassRegistry().CreatePlayer(PlayerClass.Fighter, "Wardrobe", 50);
            var armour = new ItemInstance(Def("DA108"));
            var costume = new ItemInstance(Def("DA131"));
            character.Equip(EquipmentSlot.Armor, armour);
            Assert.True(character.Inventory.TryPlaceFirstFree(costume), "costume did not fit the bag");
            InventoryCommand? sent = null;
            var controller = new HudInventoryController(null!, command =>
            {
                sent = command;
                var ok = InventoryCommands.Apply(character, command);
                return Task.FromResult(new InventoryOutcome(ok, character.InventoryRevision, GameText.None));
            });

            void Pointer(Rectangle bounds, ButtonState left)
            {
                var physical = layout.ToPhysical(bounds).Center;
                var mouse = new MouseState(physical.X, physical.Y, 0, left, ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, ButtonState.Released);
                controller.Update(OwnerState.Capture(character), layout, true, default, mouse);
            }

            var button = HudInventoryLayout.CostumeButton(origin);
            Pointer(button, ButtonState.Pressed);
            Assert.True(sent is { Action: InventoryAction.ShowCostume, Destination: 1 } && character.CostumeShown,
                "the mobile page button did not send a valid show command");
            Pointer(button, ButtonState.Released);
            var owned = OwnedItemView.Find(OwnerState.Capture(character).Items, costume.InstanceId);
            Assert.True(owned is { InBag: true }, "costume not visible in the bag");
            var bagItem = HudInventoryLayout.Bounds(origin, owned!);
            Pointer(bagItem, ButtonState.Pressed);
            Assert.True(controller.Dragging == costume.InstanceId, "the centered bag did not pick the costume up");
            var slot = HudInventoryLayout.Equipment(origin, (int)EquipmentSlot.Costume);
            Pointer(slot, ButtonState.Released);
            Pointer(slot, ButtonState.Pressed);
            Assert.True(sent is { Action: InventoryAction.Equip, Slot: EquipmentSlot.Costume }
                && character.GetEquipped(EquipmentSlot.Costume)?.InstanceId == costume.InstanceId
                && character.GetEquipped(EquipmentSlot.Armor)?.InstanceId == armour.InstanceId, "the mobile costume slot displaced armour or refused the costume");
            Pointer(slot, ButtonState.Released);
            Pointer(button, ButtonState.Pressed);
            Assert.True(sent is { Action: InventoryAction.ShowCostume, Destination: 0 } && !character.CostumeShown,
                "the mobile page could not hide the costume");
        }

        return Task.CompletedTask;
    }

    private static Task InventoryPageAsync()
    {
        var origin = HudInventoryLayout.Origin(HudLayout.Create(800, 600));
        var button = HudInventoryLayout.CostumeButton(origin);
        Assert.True(!button.Intersects(HudInventoryLayout.PairButton(origin, 0)) && !button.Intersects(HudInventoryLayout.PairButton(origin, 1))
            && HudInventoryLayout.Equipment(origin, (int)EquipmentSlot.Costume) == HudInventoryLayout.Equipment(origin, (int)EquipmentSlot.Armor),
            "the costume button or slot is out of place");

        var armour = new OwnedItemView(Guid.NewGuid(), 1, "Armour", ItemKind.Armor, 1, -1, (int)EquipmentSlot.Armor, 2, 3, "DA108");
        var worn = new OwnedItemView(Guid.NewGuid(), 2, "Costume", ItemKind.Costume, 1, -1, (int)EquipmentSlot.Costume, 2, 3, "DA131");
        var carried = new OwnedItemView(Guid.NewGuid(), 3, "Costume", ItemKind.Costume, 1, 0, -1, 2, 3, "DA133");
        Assert.True(HudInventoryLayout.Shows(armour, false) && !HudInventoryLayout.Shows(worn, false)
            && !HudInventoryLayout.Shows(armour, false, costumePage: true) && HudInventoryLayout.Shows(worn, false, costumePage: true),
            "the page showed the wrong slots");

        var slot = HudInventoryLayout.Equipment(origin, (int)EquipmentSlot.Armor).Center;
        Assert.True(HudInventoryLayout.ItemAt(origin, [armour, worn], slot, false) == armour
            && HudInventoryLayout.ItemAt(origin, [armour, worn], slot, false, costumePage: true) == worn,
            "the pointer found the covered item");
        Assert.True(HudInventoryPlacement.Of(origin, [armour], carried, slot, true, costumePage: true) is { Kind: HudPlacementKind.Fits, Slot: EquipmentSlot.Costume }
            && HudInventoryPlacement.Of(origin, [armour], carried, slot, true).Kind == HudPlacementKind.Blocked,
            "a costume was set down in the wrong slot");
        return Task.CompletedTask;
    }
}
