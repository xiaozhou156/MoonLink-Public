// SPDX-License-Identifier: MIT
#include <jni.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include "_cgo_export.h"

// Java byte arrays transport real UTF-8 (including CJK names with emoji).
// JNI's modified UTF-8 would corrupt supplementary codepoints.
static char *take(JNIEnv *env,jbyteArray input,jsize max) {
    if (!input) return NULL;
    jsize size = (*env)->GetArrayLength(env,input);
    if (size <= 0 || size > max) return NULL;
    char *out = calloc((size_t)size + 1,1);
    if (out) (*env)->GetByteArrayRegion(env,input,0,size,(jbyte *)out);
    return out;
}

JNIEXPORT jlong JNICALL Java_com_limelight_MoonNet_start
  (JNIEnv *env,jclass type,jbyteArray seed,jbyteArray profile,jbyteArray name) {
    if (!seed || (*env)->GetArrayLength(env,seed)!=32) return 0;
    unsigned char key[32] = {0};
    (*env)->GetByteArrayRegion(env,seed,0,32,(jbyte *)key);
    char *p=take(env,profile,1600), *n=take(env,name,192);
    jlong id=(p&&n)?MLStart(key,32,p,n):0;
    volatile unsigned char *k=key;
    for (int i=0;i<32;++i) k[i]=0;
    free(p);free(n);
    return id;
}
JNIEXPORT jboolean JNICALL Java_com_limelight_MoonNet_send
  (JNIEnv *env,jclass type,jlong id,jbyteArray input) {
    char *json=take(env,input,768);
    int ok=json&&MLSend(id,json);
    free(json);
    return ok?JNI_TRUE:JNI_FALSE;
}
JNIEXPORT jbyteArray JNICALL Java_com_limelight_MoonNet_next
  (JNIEnv *env,jclass type,jlong id) {
    char *out=MLNext(id);
    if (!out) return NULL;
    jsize len=(jsize)strlen(out);
    jbyteArray array=(*env)->NewByteArray(env,len);
    if (array) (*env)->SetByteArrayRegion(env,array,0,len,(jbyte*)out);
    MLFree(out);
    return array;
}
JNIEXPORT void JNICALL Java_com_limelight_MoonNet_stop
  (JNIEnv *env,jclass type,jlong id) { MLStop(id); }
