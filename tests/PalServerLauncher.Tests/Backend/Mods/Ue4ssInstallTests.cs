using PalServerLauncher.Core;
using Xunit;

namespace PalServerLauncher.Tests.Backend.Mods;

public class Ue4ssInstallTests
{
    [Theory]
    [InlineData(false, false, false, Ue4ssInstall.None)]
    [InlineData(true, false, false, Ue4ssInstall.Workshop)]
    [InlineData(false, true, true, Ue4ssInstall.Custom)]
    [InlineData(true, true, true, Ue4ssInstall.Both)]
    // A stray dwmapi.dll with no ue4ss folder is somebody else's DLL, never a UE4SS install.
    [InlineData(false, false, true, Ue4ssInstall.None)]
    [InlineData(true, false, true, Ue4ssInstall.Workshop)]
    public void Classify_maps_each_combination_of_install_locations(bool workshop, bool custom, bool loads, Ue4ssInstall expected) =>
        Assert.Equal(expected, ModService.Classify(workshop, custom, loads));

    [Fact]
    public void A_hand_install_with_its_proxy_dll_renamed_away_is_not_a_conflict() =>
        Assert.Equal(Ue4ssInstall.Workshop, ModService.Classify(workshopPresent: true, customPresent: true, customLoads: false));

    [Fact]
    public void A_hand_install_still_counts_as_custom_with_its_proxy_dll_renamed_away() =>
        Assert.Equal(Ue4ssInstall.Custom, ModService.Classify(workshopPresent: false, customPresent: true, customLoads: false));

    [Theory]
    [InlineData("shared")]
    [InlineData("Shared")]
    [InlineData("ActorDumperMod")]
    [InlineData("CheatManagerEnablerMod")]
    [InlineData("ConsoleCommandsMod")]
    [InlineData("ConsoleEnablerMod")]
    [InlineData("SplitScreenMod")]
    [InlineData("LineTraceMod")]
    [InlineData("BPML_GenericFunctions")]
    [InlineData("Keybinds")]
    [InlineData("BPModLoaderMod")]
    [InlineData("jsbLuaProfilerMod")]
    public void Default_ue4ss_folders_are_not_discovered_as_user_mods(string modName) =>
        Assert.True(ModService.IsDefaultUe4ssModName(modName));

    [Theory]
    [InlineData("BiggerBackpack")]
    [InlineData("BetterRidingGroundMounts")]
    [InlineData("AntiWaste")]
    public void User_ue4ss_mods_remain_discoverable(string modName) =>
        Assert.False(ModService.IsDefaultUe4ssModName(modName));
}
