// SPDX-License-Identifier: GPL-3.0-or-later

#include <android/native_window_jni.h>
#include <jni.h>

#include "core_awake.h"
#include "video_decoder.h"

#define JNI(type, name) extern "C" JNIEXPORT type JNICALL Java_com_the1mason_drawbold_NativeLibrary_##name

JNI(jlong, createCoreAwake)(JNIEnv*, jobject) {
    return reinterpret_cast<jlong>(new CoreAwake());
}

JNI(void, extendCoreAwake)(JNIEnv*, jobject, jlong handle) {
    reinterpret_cast<CoreAwake*>(handle)->extend();
}

JNI(void, deleteCoreAwake)(JNIEnv*, jobject, jlong handle) {
    delete reinterpret_cast<CoreAwake*>(handle);
}

JNI(jlong, createDecoder)(JNIEnv* env, jobject, jobject surface, jint width, jint height, jint refreshRate,
                           jboolean isDirect) {
    ANativeWindow* window = ANativeWindow_fromSurface(env, surface);
    if (window == nullptr) return 0;
    auto* decoder = new VideoDecoder(window, width, height, refreshRate, isDirect);
    if (decoder->ok()) return reinterpret_cast<jlong>(decoder);
    delete decoder;
    return 0;
}

JNI(jboolean, feedDecoder)(
        JNIEnv* env, jobject, jlong handle, jbyteArray bytes, jint offset, jint length, jint frame, jboolean last) {
    // Not the critical variant: feeding may block, and that would stop the garbage collector.
    jbyte* data = env->GetByteArrayElements(bytes, nullptr);
    if (data == nullptr) return JNI_FALSE;
    bool fed = reinterpret_cast<VideoDecoder*>(handle)->feed(
        reinterpret_cast<const uint8_t*>(data) + offset, length, static_cast<uint32_t>(frame), last);
    env->ReleaseByteArrayElements(bytes, data, JNI_ABORT);
    return fed;
}

JNI(jboolean, setDecoderSurface)(JNIEnv* env, jobject, jlong handle, jobject surface, jboolean isDirect) {
    ANativeWindow* window = ANativeWindow_fromSurface(env, surface);
    return window != nullptr && reinterpret_cast<VideoDecoder*>(handle)->setWindow(window, isDirect);
}

JNI(void, runDecoder)(JNIEnv* env, jobject, jlong handle, jobject listener) {
    jmethodID onShown = env->GetMethodID(env->GetObjectClass(listener), "onShown", "(IJJ)V");
    reinterpret_cast<VideoDecoder*>(handle)->run([=](const ShownFrame& frame) {
        env->CallVoidMethod(listener, onShown, static_cast<jint>(frame.number), frame.received, frame.shown);
    });
}

JNI(void, stopDecoder)(JNIEnv*, jobject, jlong handle) {
    reinterpret_cast<VideoDecoder*>(handle)->stop();
}

JNI(void, deleteDecoder)(JNIEnv*, jobject, jlong handle) {
    delete reinterpret_cast<VideoDecoder*>(handle);
}
