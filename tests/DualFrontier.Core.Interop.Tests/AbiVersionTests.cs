using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Interop.Tests;

/// <summary>
/// ABI version negotiation of the bootstrap (IDENTITY_AND_ABI_CONTRACT section
/// 3.1, versioning and negotiation). Mismatched libraries are manufactured
/// through the delegates the bootstrap calls the library with.
/// </summary>
public class AbiVersionTests
{
    private const int BuiltFor = 1 << 16;

    [Fact]
    public void Built_library_reports_version_1_0_and_is_accepted()
    {
        NativeMethods.df_abi_version().Should().Be(BuiltFor);

        Action check = () => Bootstrap.RequireCompatibleAbi(NativeMethods.df_abi_version);

        check.Should().NotThrow();
    }

    [Fact]
    public void Newer_minor_of_the_same_major_is_accepted()
    {
        Action check = () => Bootstrap.RequireCompatibleAbi(() => BuiltFor | 7);

        check.Should().NotThrow();
    }

    [Theory]
    [InlineData(0, "0.0")]
    [InlineData((2 << 16) | 3, "2.3")]
    public void Other_major_is_refused_and_both_versions_are_named(int packed, string reported)
    {
        Action check = () => Bootstrap.RequireCompatibleAbi(() => packed);

        check.Should().Throw<BootstrapFailedException>()
            .Which.Message.Should().Contain($"ABI {reported}").And.Contain("ABI 1.x");
    }

    [Fact]
    public void Library_without_the_entry_point_is_refused_with_a_readable_error()
    {
        var missing = new EntryPointNotFoundException("df_abi_version");

        Action check = () => Bootstrap.RequireCompatibleAbi(() => throw missing);

        BootstrapFailedException error = check.Should().Throw<BootstrapFailedException>().Which;
        error.Message.Should().Contain("df_abi_version").And.EndWith("unpack the game again");
        error.DeveloperHint.Should().Contain("native/DualFrontier.Core.Native");
        error.InnerException.Should().BeSameAs(missing);
    }

    public static TheoryData<Exception> WhatTheSystemSaysOfALibraryItCannotLoad() => new()
    {
        new DllNotFoundException("no such file"), new BadImageFormatException("another processor"),
    };

    [Theory]
    [MemberData(nameof(WhatTheSystemSaysOfALibraryItCannotLoad))]
    public void Library_that_is_there_and_cannot_be_loaded_is_the_systems_fault_and_the_reason_is_said(Exception cause)
    {
        // The library of this build stands beside the tests and loads, so the cause is all there is to say.
        Action run = () => Bootstrap.RunAgainst(false, () => throw cause, () => IntPtr.Zero);

        CannotStartException error = run.Should().Throw<CannotStartException>().Which;
        error.Message.Should().Match(
            $"this system cannot load the native library of the game, DualFrontier.Core.Native.* ({cause.Message}); update your system*");
        error.DeveloperHint.Should().Contain("native/DualFrontier.Core.Native");
        error.InnerException.Should().BeSameAs(cause);
    }

    [Fact]
    public void Library_file_is_missing_or_unfit_and_the_refusal_says_which()
    {
        string file = Path.Combine(Path.GetTempPath(), $"df-library-{Guid.NewGuid():N}.so");
        var cause = new DllNotFoundException("what the runtime said");

        Bootstrap.LibraryNotLoaded(file, cause).Message.Should().Be(
            $"the game is incomplete: its native library {Path.GetFileName(file)} is missing; unpack the game again");

        File.WriteAllText(file, "no library");
        try
        {
            string reason = LibraryLoad.WhyNot(file)!;
            reason.Should().Contain(file).And.NotContain("\n").And.NotContain("strace");
            Bootstrap.LibraryNotLoaded(file, cause).Message.Should().Contain($"({reason}); update your system")
                .And.NotContain("missing");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Library_that_does_not_start_is_no_fault_of_the_folder()
    {
        Action run = () => Bootstrap.RunAgainst(false, () => BuiltFor, () => IntPtr.Zero);

        run.Should().Throw<CannotStartException>()
            .Which.Message.Should().Contain("could not set itself up").And.NotContain("unpack");
    }

    [Fact]
    public void Refused_library_is_never_asked_to_bootstrap()
    {
        var calls = new List<string>();

        Action run = () => Bootstrap.RunAgainst(
            useRegistry: false,
            abiVersion: () => { calls.Add("version"); return 2 << 16; },
            engineBootstrap: () => { calls.Add("bootstrap"); return IntPtr.Zero; });

        run.Should().Throw<BootstrapFailedException>();
        calls.Should().Equal("version");
    }

    // No test can put a stale library behind Run, so what Run hands on is read from its
    // compiled body: ldftn (FE 06) names each method a delegate is made of.
    [Fact]
    public void Run_takes_the_version_from_the_library()
    {
        MethodInfo run = typeof(Bootstrap).GetMethod(nameof(Bootstrap.Run))!;
        byte[] il = run.GetMethodBody()!.GetILAsByteArray()!;

        var bound = new List<string>();
        for (int i = 0; i + 6 <= il.Length; i++)
        {
            if (il[i] == 0xFE && il[i + 1] == 0x06)
            {
                bound.Add(run.Module.ResolveMethod(BitConverter.ToInt32(il, i + 2))!.Name);
            }
        }

        bound.Should().BeEquivalentTo("df_abi_version", "df_engine_bootstrap");
    }

    [Fact]
    public void Version_is_read_before_the_engine_bootstraps()
    {
        var calls = new List<string>();

        Action run = () => Bootstrap.RunAgainst(
            useRegistry: false,
            abiVersion: () => { calls.Add("version"); return BuiltFor; },
            engineBootstrap: () => { calls.Add("bootstrap"); return IntPtr.Zero; });

        run.Should().Throw<BootstrapFailedException>("the manufactured bootstrap returns no world");
        calls.Should().Equal("version", "bootstrap");
    }
}
