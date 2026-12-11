import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import java.util.zip.ZipOutputStream

plugins {
    id("com.android.library") version "8.12.0"
    id("org.jetbrains.kotlin.android") version "2.4.0"
}

android {
    namespace = "com.microsoft.maui.essentials.ai.litertlm"
    compileSdk = 36

    defaultConfig {
        minSdk = 26
        consumerProguardFiles("consumer-rules.pro")
    }

    buildTypes {
        release {
            isMinifyEnabled = false
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
    }
}

// The shared JNI types (NativeChatRequest, NativeChatCallback, ...) come from the Essentials.AI bridge,
// which Microsoft.Maui.Essentials.AI packages. Compile against its classes without packaging them.
// The .NET build stages it in build/essentials-ai; a standalone Gradle build uses the sibling project's output.
val essentialsAiAar = providers.gradleProperty("essentialsAiAar").orElse(provider {
    listOf("build/essentials-ai/EssentialsAI-release.aar", "../EssentialsAI/build/outputs/aar/EssentialsAI-release.aar")
        .map { layout.projectDirectory.file(it).asFile }
        .firstOrNull { it.isFile }?.path ?: "../EssentialsAI/build/outputs/aar/EssentialsAI-release.aar"
})
val essentialsAiClasses = files(essentialsAiAar.map { aar ->
    val file = file(aar)
    check(file.isFile) {
        "The Essentials.AI bridge AAR '$aar' does not exist. Build src/AI/AndroidNative/EssentialsAI first, " +
            "or pass -PessentialsAiAar=<path>."
    }
    zipTree(file).matching { include("classes.jar") }
})

val liteRtLmRuntime by configurations.creating {
    isCanBeConsumed = false
    isTransitive = false
}

dependencies {
    compileOnly(essentialsAiClasses)
    compileOnly("com.google.ai.edge.litertlm:litertlm-android:0.20.0")
    compileOnly("com.google.code.gson:gson:2.14.0")
    compileOnly("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.11.0")
    // LiteRT-LM loads the LiteRT runtime and GPU accelerator from these archives' native libraries.
    // litert-api (LiteRT's general model API, NPU selection and Play model delivery) is not needed.
    liteRtLmRuntime("com.google.ai.edge.litertlm:litertlm-android:0.20.0")
    liteRtLmRuntime("com.google.ai.edge.litert:litert:2.4.0")
    liteRtLmRuntime("com.google.ai.edge.litert:litert-gpu:2.4.0")
    testImplementation(essentialsAiClasses)
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.11.0")
    testImplementation("org.json:json:20250517")
}

// Shared Kotlin, coroutine, and Gson dependencies are supplied by NuGet.
// LiteRT-LM ships no 32-bit ARM library, so LiteRT's armeabi-v7a libraries could never load: drop them.
val exportLiteRtLmRuntime = tasks.register("exportLiteRtLmRuntime") {
    val runtime: FileCollection = liteRtLmRuntime
    val output = layout.buildDirectory.dir("outputs/litertlm-runtime")
    inputs.files(runtime)
    outputs.dir(output)
    doLast {
        val directory = output.get().asFile
        directory.deleteRecursively()
        directory.mkdirs()
        runtime.files.forEach { aar ->
            ZipFile(aar).use { zip ->
                ZipOutputStream(File(directory, aar.name).outputStream()).use { out ->
                    for (entry in zip.entries()) {
                        if (entry.name.startsWith("jni/armeabi-v7a/")) continue
                        out.putNextEntry(ZipEntry(entry.name))
                        zip.getInputStream(entry).use { it.copyTo(out) }
                        out.closeEntry()
                    }
                }
            }
        }
    }
}

tasks.matching { it.name == "assembleRelease" }.configureEach {
    dependsOn("testReleaseUnitTest", exportLiteRtLmRuntime)
}
