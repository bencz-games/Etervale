using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Gameplay.UI;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Inventory;
using PristonTale.Gameplay.UI.Widgets;
using PristonTale.Simulation.Characters;
using PristonTale.Simulation.Skills;

namespace PristonTale.Tests;

internal static class MobileCompactHudTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile compact HUD fits portrait and landscape and shares belt hit geometry", Geometry);
        yield return ("mobile compact skill assignment and activation reuse binding validation", Bindings);
        yield return ("mobile compact skill profiles persist independently and preserve malformed data", Persistence);
    }

    private static Task Geometry()
    {
        foreach (var size in new[] { new Point(720, 1280), new Point(1920, 1080), new Point(320, 320), new Point(800, 600), new Point(1440, 2560) })
        {
            var layout = HudLayout.Create(size.X, size.Y);
            var viewport = new Rectangle(0, 0, layout.Width, layout.Height);
            var central = MobileCompactLayout.Central(layout);
            var source = HudBar.MobileCentralSource;
            Assert.True(viewport.Contains(central), "compact region outside viewport");
            for (var index = 0; index < HudSkillBindings.ShortcutCount; index++)
            {
                var box = MobileCompactLayout.Slot(layout, index, false);
                Assert.True(viewport.Contains(box) && !box.Intersects(central), "quick slot overlaps compact region");
                Assert.True(box.Top >= layout.Height - Math.Min(layout.Width, layout.Height) / 4, "slot left reserved area");
                Assert.True(MobileCompactLayout.SlotAt(layout, box.Center, false) == index, "quick slot hit mismatch");
                var assignment = MobileCompactLayout.Slot(layout, index, true);
                Assert.True(viewport.Contains(assignment) && MobileCompactLayout.SlotAt(layout, assignment.Center, true) == index, "assignment slot hit mismatch");
            }
            for (var index = 0; index < 3; index++)
            {
                var belt = HudInventoryLayout.Belt(Point.Zero, index);
                var p = new Point(central.X + (belt.Center.X - source.X) * central.Width / source.Width,
                    central.Y + (belt.Center.Y - source.Y) * central.Height / source.Height);
                Assert.True(MobileCompactLayout.TryCentralPoint(layout, p, out var design) && belt.Contains(design), "belt hit mismatch");
            }
        }
        return Task.CompletedTask;
    }

    private static Task Bindings()
    {
        var bindings = new HudSkillBindings();
        Assert.True(!bindings.TryAssignMobileShortcut(0) && !bindings.ActivateMobileShortcut(0), "empty assignment accepted");
        Assert.True(!bindings.SelectMobileSkill(42), "unlearned skill selected");
        Assert.True(bindings.SelectMobileSkill(HudSkillBindings.BasicAttackId), "basic attack not selected");
        Assert.True(bindings.TryAssignMobileShortcut(0) && bindings.TryAssignMobileShortcut(7), "slot assignment rejected");
        Assert.True(bindings.Shortcut(0).SkillId == 0 && bindings.ActivateMobileShortcut(7) && bindings.MobileSkillRight, "slot reassignment or activation failed");
        bindings.ClearMobileChoice();
        Assert.True(!bindings.TryAssignMobileShortcut(1) && !bindings.ActivateMobileShortcut(-1), "stale or invalid assignment accepted");
        Skill left = new() { Code = 42, Name = "Left", Tier = JobTier.Job1, Category = SkillCategory.ActiveAttack, MouseUse = SkillMouseUse.Left };
        Skill right = new() { Code = 43, Name = "Right", Tier = JobTier.Job1, Category = SkillCategory.ActiveAttack, MouseUse = SkillMouseUse.Right };
        bindings.SyncLearned([left, right], [new OwnedSkillView(42, 1), new OwnedSkillView(43, 1)]);
        Assert.True(bindings.SelectMobileSkill(42) && bindings.TryAssignMobileShortcut(1), "left-only skill assignment");
        Assert.True(bindings.SelectMobileSkill(43) && bindings.TryAssignMobileShortcut(2), "right-only skill assignment");
        Assert.True(bindings.ActivateMobileShortcut(1) && !bindings.MobileSkillRight && bindings.LeftSkillId == 42, "left-only activation");
        Assert.True(bindings.ActivateMobileShortcut(2) && bindings.MobileSkillRight && bindings.RightSkillId == 43, "right-only activation");
        Assert.True(bindings.ActivateMobileSocket(false) && !bindings.MobileSkillRight, "compact socket activation");
        bindings.SyncLearned([left, right], [new OwnedSkillView(43, 1)]);
        Assert.True(!bindings.ActivateMobileShortcut(1) && bindings.MobileShortcut(1).SkillId == 0, "lost skill remained usable");
        return Task.CompletedTask;
    }

    private static async Task Persistence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "etervale-mobile-skills-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "mobile-skill-shortcuts.json");
        try
        {
            var store = new MobileSkillShortcutStore(path, ConsoleClientLog.Instance);
            try
            {
                var first = new HudSkillBindings();
                var second = new HudSkillBindings();
                Assert.True(first.Assign(0, HudSkillBindings.BasicAttackId, SkillMouseUse.Left), "first binding");
                Assert.True(second.Assign(7, HudSkillBindings.BasicAttackId, SkillMouseUse.Right), "second binding");
                Assert.True(store.QueueSave("class:first", first) && store.QueueSave("class:second", second), "profile save rejected");
            }
            finally
            {
                await store.CompleteAsync();
            }
            var reader = new MobileSkillShortcutStore(path, ConsoleClientLog.Instance);
            try
            {
                var first = new HudSkillBindings();
                var second = new HudSkillBindings();
                reader.Restore("class:first", first);
                reader.Restore("class:second", second);
                Assert.True(first.ActivateMobileShortcut(0) && !first.MobileSkillRight && !first.ActivateMobileShortcut(7), "first profile mixed");
                Assert.True(second.ActivateMobileShortcut(7) && second.MobileSkillRight && !second.ActivateMobileShortcut(0), "second profile mixed");
            }
            finally
            {
                await reader.CompleteAsync();
            }
            await File.WriteAllTextAsync(path, "invalid json");
            var damaged = new MobileSkillShortcutStore(path, ConsoleClientLog.Instance);
            try
            {
                Assert.True(!damaged.QueueSave("class:first", new HudSkillBindings()), "damaged file was writable");
            }
            finally
            {
                await damaged.CompleteAsync();
            }
            Assert.True(await File.ReadAllTextAsync(path) == "invalid json", "damaged file overwritten");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
