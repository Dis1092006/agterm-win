using AgTerm.Core.Model;

namespace AgTerm.Xterm;

public enum SidebarPointerGesture
{
    Tap,
    DoubleTap,
}

public enum SidebarKeyboardGesture
{
    Enter,
    Space,
    F2,
}

public enum SidebarGestureAction
{
    None,
    SelectSession,
    ActivateSession,
    ToggleWorkspace,
    Rename,
}

/// <summary>
/// Maps a row gesture to its action. A workspace row folds and renames in every view that shows one:
/// the ordinary tree and the flagged tree layout. The flat flagged lists have no workspace rows.
/// </summary>
public static class SidebarGesturePolicy
{
    public static SidebarGestureAction Decide(
        SidebarRowKind kind,
        SidebarMode mode,
        SidebarPointerGesture gesture)
    {
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(mode) || !Enum.IsDefined(gesture))
        {
            return SidebarGestureAction.None;
        }

        if (gesture == SidebarPointerGesture.DoubleTap)
        {
            return kind == SidebarRowKind.Session ? SidebarGestureAction.Rename : SidebarGestureAction.None;
        }

        if (kind == SidebarRowKind.Session)
        {
            return SidebarGestureAction.ActivateSession;
        }

        if (kind == SidebarRowKind.Workspace)
        {
            return SidebarGestureAction.ToggleWorkspace;
        }

        return SidebarGestureAction.None;
    }

    /// <summary>A pointer tap. With workspaceRowClickExpands off a workspace row folds on its chevron only;
    /// the keyboard does not ask the setting.</summary>
    public static SidebarGestureAction DecideTap(
        SidebarRowKind kind,
        SidebarMode mode,
        bool onChevron,
        bool rowClickExpands)
    {
        var action = Decide(kind, mode, SidebarPointerGesture.Tap);
        return action == SidebarGestureAction.ToggleWorkspace && !onChevron && !rowClickExpands
            ? SidebarGestureAction.None
            : action;
    }

    /// <summary>A pointer double tap renames. A workspace row does so only while its single tap does nothing:
    /// otherwise the fold would have to wait for the double-click interval.</summary>
    public static SidebarGestureAction DecideDoubleTap(
        SidebarRowKind kind,
        SidebarMode mode,
        bool onChevron,
        bool rowClickExpands)
    {
        if (kind == SidebarRowKind.Workspace && Enum.IsDefined(mode) && !onChevron && !rowClickExpands)
        {
            return SidebarGestureAction.Rename;
        }

        return Decide(kind, mode, SidebarPointerGesture.DoubleTap);
    }

    public static SidebarGestureAction DecideKeyboard(
        SidebarRowKind kind,
        SidebarMode mode,
        SidebarKeyboardGesture gesture)
    {
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(mode) || !Enum.IsDefined(gesture))
        {
            return SidebarGestureAction.None;
        }

        if (gesture == SidebarKeyboardGesture.F2)
        {
            if (kind == SidebarRowKind.Session)
            {
                return SidebarGestureAction.Rename;
            }

            if (kind == SidebarRowKind.Workspace)
            {
                return SidebarGestureAction.Rename;
            }

            return SidebarGestureAction.None;
        }

        if (gesture == SidebarKeyboardGesture.Space)
        {
            if (kind == SidebarRowKind.Workspace)
            {
                return SidebarGestureAction.ToggleWorkspace;
            }

            return SidebarGestureAction.None;
        }

        return Decide(kind, mode, SidebarPointerGesture.Tap);
    }

    public static SidebarGestureAction DecideKeyboard(
        SidebarRowKind kind,
        SidebarMode mode,
        SidebarKeyboardGesture gesture,
        bool isSelected)
    {
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(mode) || !Enum.IsDefined(gesture))
        {
            return SidebarGestureAction.None;
        }

        if (kind == SidebarRowKind.Session && gesture == SidebarKeyboardGesture.Enter)
        {
            return isSelected
                ? SidebarGestureAction.ActivateSession
                : SidebarGestureAction.SelectSession;
        }

        return DecideKeyboard(kind, mode, gesture);
    }
}
