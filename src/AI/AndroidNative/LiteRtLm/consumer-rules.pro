-keep class com.microsoft.maui.essentials.ai.litertlm.LiteRtLmNativeClient { *; }
-keep class com.microsoft.maui.essentials.ai.litertlm.LiteRtLmNative { *; }
-keep interface com.microsoft.maui.essentials.ai.litertlm.NativeLoadCallback { *; }
-keep class com.microsoft.maui.essentials.ai.NativeModelStatus { *; }
-keep class com.microsoft.maui.essentials.ai.NativeFunctionCall { *; }
-keep interface com.microsoft.maui.essentials.ai.NativeCheckStatusCallback { *; }
# LiteRT-LM's JNI code calls back into its Kotlin classes by name.
-keep class com.google.ai.edge.litertlm.** { *; }
