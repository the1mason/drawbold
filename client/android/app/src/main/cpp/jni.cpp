// SPDX-License-Identifier: GPL-3.0-or-later

#include <jni.h>

extern "C" JNIEXPORT jstring JNICALL
Java_com_the1mason_drawbold_NativeLibrary_version(JNIEnv* env, jobject) {
    return env->NewStringUTF("Drawbold 0.1.0");
}
