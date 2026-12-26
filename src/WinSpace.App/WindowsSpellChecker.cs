using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using WinSpace.Core;

namespace WinSpace;

/// <summary>The spell checker built into Windows (the one Edge and Mail use), through its COM API.</summary>
internal sealed class WindowsSpellChecker : ISpellingProvider
{
    private readonly ISpellChecker _checker;

    private WindowsSpellChecker(ISpellChecker checker, string language)
    {
        _checker = checker;
        Language = language;
    }

    public string Language { get; }

    /// <summary>Creates a checker for <paramref name="language"/>, falling back to en-US; null if Windows has none.</summary>
    public static WindowsSpellChecker? TryCreate(string language)
    {
        try
        {
            var factory = (ISpellCheckerFactory)new SpellCheckerFactoryClass();
            foreach (var tag in new[] { language, "en-US" })
            {
                if (factory.IsSupported(tag, out var supported) != 0 || supported == 0) continue;
                if (factory.CreateSpellChecker(tag, out var checker) == 0 && checker is not null)
                    return new WindowsSpellChecker(checker, tag);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        return null;
    }

    public IReadOnlyList<SpellingIssue> Check(string text)
    {
        var issues = new List<SpellingIssue>();
        if (_checker.Check(text, out var errors) != 0 || errors is null) return issues;
        try
        {
            while (errors.Next(out var error) == 0 && error is not null)
            {
                error.get_StartIndex(out var start);
                error.get_Length(out var length);
                error.get_CorrectiveAction(out var action);
                error.get_Replacement(out var replacement);
                issues.Add(new SpellingIssue((int)start, (int)length, (SpellAction)action, replacement));
                Marshal.ReleaseComObject(error);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(errors);
        }
        return issues;
    }

    /// <summary>True when Windows considers the single word correct (it knows many names and rare words).</summary>
    public bool IsCorrect(string word)
    {
        try
        {
            return Check(word).Count == 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    /// <summary>Adds a word to Windows' own user dictionary, which Edge, Mail and others share.</summary>
    public void AddWord(string word)
    {
        try
        {
            _checker.Add(word);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public IReadOnlyList<string> Suggest(string word)
    {
        var list = new List<string>();
        if (_checker.Suggest(word, out var suggestions) != 0 || suggestions is null) return list;
        try
        {
            var one = new string[1];
            while (list.Count < 10 && suggestions.Next(1, one, IntPtr.Zero) == 0)
                list.Add(one[0]);
        }
        finally
        {
            Marshal.ReleaseComObject(suggestions);
        }
        return list;
    }

    // ---- COM declarations (spellcheck.h). Only the vtable prefix we call is declared.

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    private class SpellCheckerFactoryClass { }

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        [PreserveSig] int get_SupportedLanguages(out IEnumString languages);
        [PreserveSig] int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag, out int value);
        [PreserveSig] int CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag, out ISpellChecker value);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [PreserveSig] int get_LanguageTag([MarshalAs(UnmanagedType.LPWStr)] out string value);
        [PreserveSig] int Check([MarshalAs(UnmanagedType.LPWStr)] string text, out IEnumSpellingError value);
        [PreserveSig] int Suggest([MarshalAs(UnmanagedType.LPWStr)] string word, out IEnumString value);
        [PreserveSig] int Add([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig] int Next(out ISpellingError value);
    }

    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellingError
    {
        [PreserveSig] int get_StartIndex(out uint value);
        [PreserveSig] int get_Length(out uint value);
        [PreserveSig] int get_CorrectiveAction(out int value);
        [PreserveSig] int get_Replacement([MarshalAs(UnmanagedType.LPWStr)] out string value);
    }
}
