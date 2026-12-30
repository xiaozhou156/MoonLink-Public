// SPDX-License-Identifier: GPL-3.0-or-later
package com.limelight;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;
import java.security.KeyStore;
import java.security.SecureRandom;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Only the native controller can access the identity or issue session commands. */
final class MoonNet {
    static { System.loadLibrary("moonnet"); }
    static native long start(byte[] seed, byte[] profile, byte[] name);
    static native boolean send(long token,byte[] json);
    static native byte[] next(long token);
    static native void stop(long token);

    private static final String ALIAS="MoonLink.Network.v1";
    static synchronized byte[] key(Context context) throws Exception {
        SharedPreferences p=context.getSharedPreferences("NetworkIdentity",0);
        KeyStore store=KeyStore.getInstance("AndroidKeyStore");
        store.load(null);
        String record=p.getString("encrypted",null);
        SecretKey key=(SecretKey)store.getKey(ALIAS,null);
        if(key==null) {
            if(record!=null) throw new IllegalStateException("Device key unavailable");
            KeyGenerator gen=KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES,"AndroidKeyStore");
            gen.init(new KeyGenParameterSpec.Builder(ALIAS,
                KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setKeySize(256)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setRandomizedEncryptionRequired(true).build());
            key=gen.generateKey();
        }
        Cipher aes=Cipher.getInstance("AES/GCM/NoPadding");
        if(record!=null) {
            byte[] sealed=Base64.decode(record,Base64.NO_WRAP);
            if(sealed.length!=60) throw new IllegalStateException("Invalid identity");
            aes.init(Cipher.DECRYPT_MODE,key,new GCMParameterSpec(128,sealed,0,12));
            return aes.doFinal(sealed,12,sealed.length-12);
        }
        byte[] seed=new byte[32];
        new SecureRandom().nextBytes(seed);
        try {
            aes.init(Cipher.ENCRYPT_MODE,key);
            byte[] iv=aes.getIV(),cipher=aes.doFinal(seed);
            if(iv.length!=12||cipher.length!=48)throw new IllegalStateException("Invalid storage");
            byte[] sealed=Arrays.copyOf(iv,60);
            System.arraycopy(cipher,0,sealed,12,48);
            if(!p.edit().putString("encrypted",Base64.encodeToString(sealed,Base64.NO_WRAP)).commit())
                throw new IllegalStateException("Cannot save identity");
            return seed;
        }catch(Exception failure){Arrays.fill(seed,(byte)0);throw failure;}
    }
}
