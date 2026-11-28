plugins {
    id("com.android.library") version "8.12.0"
    id("org.jetbrains.kotlin.android") version "2.4.0"
}

android {
    namespace = "com.microsoft.maui.essentials.ai"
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

val mlKitRuntime by configurations.creating {
    isCanBeConsumed = false
    isTransitive = false
}

val liteRtLmRuntime by configurations.creating {
    isCanBeConsumed = false
    isTransitive = false
}

dependencies {
    compileOnly("com.google.mlkit:genai-prompt:1.0.0-beta5")
    compileOnly("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.11.0")
    mlKitRuntime("com.google.mlkit:genai-prompt:1.0.0-beta5")
    mlKitRuntime("com.google.mlkit:genai-common:1.0.0-beta5")
    mlKitRuntime("com.google.mlkit:genai-schema:1.0.0-alpha2")
    compileOnly("com.google.ai.edge.litertlm:litertlm-android:0.20.0")
    compileOnly("com.google.code.gson:gson:2.14.0")
    // LiteRT-LM loads the LiteRT runtime and GPU accelerator from these archives' native libraries.
    liteRtLmRuntime("com.google.ai.edge.litertlm:litertlm-android:0.20.0")
    liteRtLmRuntime("com.google.ai.edge.litert:litert:2.4.0")
    liteRtLmRuntime("com.google.ai.edge.litert:litert-gpu:2.4.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("com.google.mlkit:genai-prompt:1.0.0-beta5")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-test:1.11.0")
    testImplementation("org.json:json:20250517")
    testImplementation("com.google.ai.edge.litertlm:litertlm-android:0.20.0")
    testImplementation("com.google.code.gson:gson:2.14.0")
}

// Shared Kotlin, AndroidX and Google dependencies are supplied by NuGet.
val exportMlKitRuntime = tasks.register<Sync>("exportMlKitRuntime") {
    from(mlKitRuntime)
    into(layout.buildDirectory.dir("outputs/mlkit-runtime"))
}

val exportLiteRtLmRuntime = tasks.register<Sync>("exportLiteRtLmRuntime") {
    from(liteRtLmRuntime)
    into(layout.buildDirectory.dir("outputs/litertlm-runtime"))
}

tasks.matching { it.name == "assembleRelease" }.configureEach {
    dependsOn("testReleaseUnitTest", exportMlKitRuntime, exportLiteRtLmRuntime)
}
