#if NET10_0
#nullable enable
using System.Reflection;
using Microsoft.Maui.Controls;
using MauiPoint = Microsoft.Maui.Graphics.Point;

namespace Microsoft.Maui.Platforms.Windows.WPF;

// MAUI 10 keeps the gesture Send* entry points internal (MAUI 11 makes them public). These extension
// methods mirror the MAUI 11 signatures so WPFGesturePlatformManager compiles unchanged for both target
// frameworks; inaccessible instance members are skipped by overload resolution, so these bind on net10.
static class GestureCompat
{
	const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	static readonly Type PositionType = typeof(Func<IElement?, MauiPoint?>);
	static readonly Type[] PointerParameters = [typeof(View), PositionType, typeof(PlatformPointerEventArgs), typeof(ButtonsMask)];

	static readonly MethodInfo PointerEntered = Find(typeof(PointerGestureRecognizer), "SendPointerEntered", typeof(void), PointerParameters);
	static readonly MethodInfo PointerExited = Find(typeof(PointerGestureRecognizer), "SendPointerExited", typeof(void), PointerParameters);
	static readonly MethodInfo PointerMoved = Find(typeof(PointerGestureRecognizer), "SendPointerMoved", typeof(void), PointerParameters);
	static readonly MethodInfo PointerPressed = Find(typeof(PointerGestureRecognizer), "SendPointerPressed", typeof(void), PointerParameters);
	static readonly MethodInfo PointerReleased = Find(typeof(PointerGestureRecognizer), "SendPointerReleased", typeof(void), PointerParameters);
	static readonly MethodInfo Tapped = Find(typeof(TapGestureRecognizer), "SendTapped", typeof(void), typeof(View), PositionType);
	static readonly MethodInfo DragStarting = Find(typeof(DragGestureRecognizer), "SendDragStarting", typeof(DragStartingEventArgs), typeof(View), PositionType, typeof(PlatformDragStartingEventArgs));
	static readonly MethodInfo DropCompleted = Find(typeof(DragGestureRecognizer), "SendDropCompleted", typeof(void), typeof(DropCompletedEventArgs));
	static readonly MethodInfo DragLeave = Find(typeof(DropGestureRecognizer), "SendDragLeave", typeof(void), typeof(Microsoft.Maui.Controls.DragEventArgs));
	static readonly MethodInfo Drop = Find(typeof(DropGestureRecognizer), "SendDrop", typeof(Task), typeof(DropEventArgs));

	internal static IReadOnlyList<MethodInfo> ResolvedMethods =>
		[PointerEntered, PointerExited, PointerMoved, PointerPressed, PointerReleased, Tapped, DragStarting, DropCompleted, DragLeave, Drop];

	static MethodInfo Find(Type type, string name, Type returnType, params Type[] parameterTypes)
	{
		var method = type.GetMethod(name, InstanceFlags, binder: null, parameterTypes, modifiers: null);
		return method is not null && method.ReturnType == returnType
			? method
			: throw new MissingMethodException(type.FullName, name);
	}

	static object? Invoke(MethodInfo method, object target, params object?[] args)
	{
		try
		{
			return method.Invoke(target, args);
		}
		catch (TargetInvocationException ex) when (ex.InnerException is not null)
		{
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
			throw;
		}
	}

	public static void SendPointerEntered(this PointerGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition, PlatformPointerEventArgs? platformArgs = null, ButtonsMask button = ButtonsMask.Primary) =>
		Invoke(PointerEntered, recognizer, sender, getPosition, platformArgs, button);

	public static void SendPointerExited(this PointerGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition, PlatformPointerEventArgs? platformArgs = null, ButtonsMask button = ButtonsMask.Primary) =>
		Invoke(PointerExited, recognizer, sender, getPosition, platformArgs, button);

	public static void SendPointerMoved(this PointerGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition, PlatformPointerEventArgs? platformArgs = null, ButtonsMask button = ButtonsMask.Primary) =>
		Invoke(PointerMoved, recognizer, sender, getPosition, platformArgs, button);

	public static void SendPointerPressed(this PointerGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition, PlatformPointerEventArgs? platformArgs = null, ButtonsMask button = ButtonsMask.Primary) =>
		Invoke(PointerPressed, recognizer, sender, getPosition, platformArgs, button);

	public static void SendPointerReleased(this PointerGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition, PlatformPointerEventArgs? platformArgs = null, ButtonsMask button = ButtonsMask.Primary) =>
		Invoke(PointerReleased, recognizer, sender, getPosition, platformArgs, button);

	public static void SendTapped(this TapGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition = null) =>
		Invoke(Tapped, recognizer, sender, getPosition);

	public static DragStartingEventArgs SendDragStarting(this DragGestureRecognizer recognizer, View sender, Func<IElement?, MauiPoint?>? getPosition = null, PlatformDragStartingEventArgs? platformArgs = null) =>
		(DragStartingEventArgs)Invoke(DragStarting, recognizer, sender, getPosition, platformArgs)!;

	public static void SendDropCompleted(this DragGestureRecognizer recognizer, DropCompletedEventArgs args) =>
		Invoke(DropCompleted, recognizer, args);

	public static void SendDragLeave(this DropGestureRecognizer recognizer, Microsoft.Maui.Controls.DragEventArgs args) =>
		Invoke(DragLeave, recognizer, args);

	public static Task SendDrop(this DropGestureRecognizer recognizer, DropEventArgs args) =>
		(Task)Invoke(Drop, recognizer, args)!;
}
#endif