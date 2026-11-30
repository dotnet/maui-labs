// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;

namespace Com.Microsoft.Maui.Essentials.AI;

// These bridge types are bound publicly only so other Essentials.AI provider packages (such as
// Microsoft.Maui.Essentials.AI.LiteRtLm) can bind Kotlin bridges that share them. They are not app APIs.

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeChatRequest;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeChatMessage;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeContentPart;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeChatOptions;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeChatResponse;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeFunctionCall;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeChatError;

[EditorBrowsable(EditorBrowsableState.Never)]
partial interface INativeChatCallback;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeCancellation;

[EditorBrowsable(EditorBrowsableState.Never)]
partial class NativeModelStatus;

[EditorBrowsable(EditorBrowsableState.Never)]
partial interface INativeCheckStatusCallback;
