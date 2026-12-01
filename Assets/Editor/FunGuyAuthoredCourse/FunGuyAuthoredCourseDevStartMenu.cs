#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Editor Play Mode developer jumps for the separate authored prototype only.</summary>
public static class FunGuyAuthoredCourseDevStartMenu
{
    const string MenuRoot = "Tools/FunGuy/Authored Course/Dev Starts/";

    static AuthoredCourseDevStarts Controller()
    {
        if (!Application.isPlaying ||
            !AuthoredFixedEnvironmentProvider.IsIsolatedCourseScene(SceneManager.GetActiveScene().path))
        {
            Debug.LogWarning("[AuthoredCourseDevStarts] Open the authored prototype and enter Play Mode first.");
            return null;
        }
        var controller = Object.FindFirstObjectByType<AuthoredCourseDevStarts>(
            FindObjectsInactive.Include);
        if (controller == null || !controller.isActiveAndEnabled)
        {
            Debug.LogError("[AuthoredCourseDevStarts] Missing or disabled prototype developer-start component.");
            return null;
        }
        return controller;
    }

    public static bool Choose(AuthoredCourseDevStarts.Point point)
    {
        var controller = Controller();
        return controller != null && controller.RequestStart(point);
    }

    [MenuItem(MenuRoot + "00 Return To Hammock")]
    static void Hammock() { Choose(AuthoredCourseDevStarts.Point.Hammock); }
    [MenuItem(MenuRoot + "01 Before Spring Z465")]
    static void SpringBefore() { Choose(AuthoredCourseDevStarts.Point.BeforeSpring); }
    [MenuItem(MenuRoot + "02 After Spring Z495")]
    static void SpringAfter() { Choose(AuthoredCourseDevStarts.Point.AfterSpring); }
    [MenuItem(MenuRoot + "03 Spring Main Z815")]
    static void SpringMain() { Choose(AuthoredCourseDevStarts.Point.SpringMain); }
    [MenuItem(MenuRoot + "04 Before Fall Z1105")]
    static void FallBefore() { Choose(AuthoredCourseDevStarts.Point.BeforeFall); }
    [MenuItem(MenuRoot + "05 After Fall Z1135")]
    static void FallAfter() { Choose(AuthoredCourseDevStarts.Point.AfterFall); }
    [MenuItem(MenuRoot + "06 Fall Main Z1450")]
    static void FallMain() { Choose(AuthoredCourseDevStarts.Point.FallMain); }
    [MenuItem(MenuRoot + "07 Before Late Swamp Z1745")]
    static void SwampBefore() { Choose(AuthoredCourseDevStarts.Point.BeforeLateSwamp); }
    [MenuItem(MenuRoot + "08 After Late Swamp Z1785")]
    static void SwampAfter() { Choose(AuthoredCourseDevStarts.Point.AfterLateSwamp); }
    [MenuItem(MenuRoot + "09 Late Swamp Main Z1955")]
    static void SwampMain() { Choose(AuthoredCourseDevStarts.Point.LateSwampMain); }
    [MenuItem(MenuRoot + "10 Near Finale Z2284")]
    static void Finale() { Choose(AuthoredCourseDevStarts.Point.NearFinale); }

    [MenuItem(MenuRoot + "00 Return To Hammock", true)]
    static bool ValidateHammock() => Available();
    [MenuItem(MenuRoot + "01 Before Spring Z465", true)]
    static bool ValidateSpringBefore() => Available();
    [MenuItem(MenuRoot + "02 After Spring Z495", true)]
    static bool ValidateSpringAfter() => Available();
    [MenuItem(MenuRoot + "03 Spring Main Z815", true)]
    static bool ValidateSpringMain() => Available();
    [MenuItem(MenuRoot + "04 Before Fall Z1105", true)]
    static bool ValidateFallBefore() => Available();
    [MenuItem(MenuRoot + "05 After Fall Z1135", true)]
    static bool ValidateFallAfter() => Available();
    [MenuItem(MenuRoot + "06 Fall Main Z1450", true)]
    static bool ValidateFallMain() => Available();
    [MenuItem(MenuRoot + "07 Before Late Swamp Z1745", true)]
    static bool ValidateSwampBefore() => Available();
    [MenuItem(MenuRoot + "08 After Late Swamp Z1785", true)]
    static bool ValidateSwampAfter() => Available();
    [MenuItem(MenuRoot + "09 Late Swamp Main Z1955", true)]
    static bool ValidateSwampMain() => Available();
    [MenuItem(MenuRoot + "10 Near Finale Z2284", true)]
    static bool ValidateFinale() => Available();

    static bool Available() =>
        Application.isPlaying &&
        AuthoredFixedEnvironmentProvider.IsIsolatedCourseScene(SceneManager.GetActiveScene().path);
}
#endif
