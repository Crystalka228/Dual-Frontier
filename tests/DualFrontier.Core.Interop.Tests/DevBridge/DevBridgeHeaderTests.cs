using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Core.Interop.DevBridge;
using Xunit;

namespace DualFrontier.Core.Interop.Tests.DevBridge;

/// <summary>
/// The bridge contract is written twice, in <c>df_devbridge.h</c> and in the
/// managed mirror; these tests hold the two together.
/// </summary>
public class DevBridgeHeaderTests
{
    private static readonly string Header = CHeader.ReadText("df_devbridge.h");
    private static readonly string Capi = CHeader.ReadText("df_capi.h");

    [Fact]
    public void Header_and_mirror_say_the_same()
    {
        // Joined, so that a failure prints every difference and not the first alone.
        string.Join('\n', MirrorComparison.Differences(Header, Capi)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("OP_SIM_STEP 0x0304", "OP_SIM_STEP 0x0308", "operation SimStep")]
    [InlineData("#define DF_DEVBRIDGE_OP_QUIT 0x0404", "", "operation Quit")]
    [InlineData("OP_QUIT 0x0404", "OP_QUIT 0x0404\n#define DF_DEVBRIDGE_OP_EXTRA 0x0407", "operation Extra")]
    [InlineData("DF_COND_BUSY               7", "DF_COND_BUSY               8", "status CondBusy")]
    [InlineData("DF_COND_BUSY               7", "DF_COND_WORLD_BUSY         7", "DF_COND_WORLD_BUSY")]
    [InlineData("VERSION_MINOR 2", "VERSION_MINOR 3", "constant VersionMinor")]
    [InlineData("PAUSED_BY_SCREEN 8", "PAUSED_BY_SCREEN 4", "constant PausedByScreen")]
    [InlineData("MAX_STEP_TICKS 1000", "MAX_STEP_TICKS 999", "constant MaxStepTicks")]
    [InlineData("KEY_RELEASE 2", "KEY_RELEASE 3", "constant KeyRelease")]
    [InlineData("    int32_t  y;", "    uint32_t y;", "df_devbridge_input_mouse_request.y")]
    [InlineData("uint32_t offset;\n    uint32_t limit;", "uint32_t limit;\n    uint32_t offset;", "df_devbridge_entity_query_request.limit")]
    [InlineData("    uint32_t ticks_run;", "    uint64_t ticks_run;", "df_devbridge_sim_state.ticks_run")]
    [InlineData("    int64_t  frame_index;", "    uint64_t frame_index;", "df_devbridge_frame.frame_index")]
    [InlineData("    float zoom;\n} ", "    float zoom;\n    float angle;\n} ", "df_devbridge_camera_set_request")]
    [InlineData("    uint32_t ticks;\n", "    uint32_t tick;\n", "df_devbridge_sim_step_request.tick")]
    [InlineData("    uint32_t alive;", "    int32_t  alive;", "df_devbridge_entity_count.alive")]
    [InlineData("} df_devbridge_hello;", "} df_devbridge_greeting;", "struct DevBridgeHello")]
    [InlineData("uint32_t out_cap,", "uint64_t out_cap,", "df_devbridge_table.call")]
    [InlineData("df_devbridge_native_table(df_world_handle world,", "df_devbridge_native_table(uint32_t world,", "export df_devbridge_native_table")]
    public void Change_on_one_side_only_is_found(string text, string changed, string named)
    {
        Header.Should().Contain(text, "the case changes text that is there");

        IReadOnlyList<string> differences =
            MirrorComparison.Differences(Header.Replace(text, changed, StringComparison.Ordinal), Capi);

        differences.Should().Contain(line => line.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public void Constant_that_is_not_a_plain_number_is_an_error()
    {
        string changed = Header.Replace("OP_QUIT 0x0404", "OP_QUIT (0x0400 | 4)", StringComparison.Ordinal);

        Action compare = () => MirrorComparison.Differences(changed, Capi);

        compare.Should().Throw<FormatException>().WithMessage("*DF_DEVBRIDGE_OP_QUIT*");
    }

    [Fact]
    public void Every_operation_has_a_number_of_its_own_in_a_known_group()
    {
        DevBridgeOp[] ops = Enum.GetValues<DevBridgeOp>();
        uint[] groups =
        [
            DevBridgeContract.GroupNativeSim, DevBridgeContract.GroupAny,
            DevBridgeContract.GroupSim, DevBridgeContract.GroupMain,
        ];

        ops.Should().OnlyHaveUniqueItems();
        ops.Select(DevBridgeContract.GroupOf).Should().OnlyContain(group => groups.Contains(group));
    }
}
