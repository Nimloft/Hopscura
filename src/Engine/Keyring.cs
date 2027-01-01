using System;
using System.Runtime.InteropServices;

namespace Hopscura {

// The keyring of a Linux desktop, which GNOME and KDE unlock when the person signs in. It keeps account keys encrypted.
// Everything here can wait for the person, because the desktop may ask to unlock it. False or empty is: there is none, or it refused.
public static class Keyring {
 const string Secret1="libsecret-1.so.0",Glib="libglib-2.0.so.0",Kind="com.nimloft.hopscura";
 [DllImport(Secret1)] static extern IntPtr secret_schema_newv([MarshalAs(UnmanagedType.LPUTF8Str)] string name,int flags,IntPtr types);
 [DllImport(Secret1)] static extern void secret_schema_unref(IntPtr schema);
 [DllImport(Secret1)] static extern int secret_password_storev_sync(IntPtr schema,IntPtr values,IntPtr collection,[MarshalAs(UnmanagedType.LPUTF8Str)] string label,[MarshalAs(UnmanagedType.LPUTF8Str)] string password,IntPtr cancel,ref IntPtr error);
 [DllImport(Secret1)] static extern IntPtr secret_password_lookupv_sync(IntPtr schema,IntPtr values,IntPtr cancel,ref IntPtr error);
 [DllImport(Secret1)] static extern int secret_password_clearv_sync(IntPtr schema,IntPtr values,IntPtr cancel,ref IntPtr error);
 [DllImport(Secret1)] static extern void secret_password_free(IntPtr password);
 [DllImport(Glib)] static extern IntPtr g_hash_table_new(IntPtr hash,IntPtr equal);
 [DllImport(Glib)] static extern int g_hash_table_insert(IntPtr table,IntPtr key,IntPtr value);
 [DllImport(Glib)] static extern void g_hash_table_unref(IntPtr table);
 [DllImport(Glib)] static extern void g_error_free(IntPtr error);
 delegate T Use<T>(IntPtr schema,IntPtr values,ref IntPtr error);
 // One text attribute, "key", says which of ours it is.
 static T With<T>(string name,Use<T> act){
  if(!Os.Linux)return default(T);
  IntPtr lib=IntPtr.Zero,types=IntPtr.Zero,values=IntPtr.Zero,schema=IntPtr.Zero,key=IntPtr.Zero,value=IntPtr.Zero,error=IntPtr.Zero;
  try{
   lib=NativeLibrary.Load(Glib);IntPtr hash=NativeLibrary.GetExport(lib,"g_str_hash"),equal=NativeLibrary.GetExport(lib,"g_str_equal");
   key=Marshal.StringToCoTaskMemUTF8("key");value=Marshal.StringToCoTaskMemUTF8(name);
   types=g_hash_table_new(hash,equal);g_hash_table_insert(types,key,IntPtr.Zero);      // 0: text
   values=g_hash_table_new(hash,equal);g_hash_table_insert(values,key,value);
   schema=secret_schema_newv(Kind,0,types);if(schema==IntPtr.Zero)return default(T);
   var made=act(schema,values,ref error);return error==IntPtr.Zero?made:default(T);
  }catch(DllNotFoundException){return default(T);}catch(EntryPointNotFoundException){return default(T);}
  finally{
   if(error!=IntPtr.Zero)g_error_free(error);if(schema!=IntPtr.Zero)secret_schema_unref(schema);if(types!=IntPtr.Zero)g_hash_table_unref(types);if(values!=IntPtr.Zero)g_hash_table_unref(values);
   Marshal.FreeCoTaskMem(key);Marshal.FreeCoTaskMem(value);if(lib!=IntPtr.Zero)NativeLibrary.Free(lib);
  }
 }
 static string Read(string name){
  return With(name,(IntPtr s,IntPtr v,ref IntPtr e)=>{
   var p=secret_password_lookupv_sync(s,v,IntPtr.Zero,ref e);if(p==IntPtr.Zero)return "";
   try{return Marshal.PtrToStringUTF8(p);}finally{secret_password_free(p);}
  })??"";
 }
 static bool Write(string name,string key){return With(name,(IntPtr s,IntPtr v,ref IntPtr e)=>secret_password_storev_sync(s,v,IntPtr.Zero,"Hopscura: "+name,key,IntPtr.Zero,ref e)!=0);}
 static void Drop(string name){With(name,(IntPtr s,IntPtr v,ref IntPtr e)=>secret_password_clearv_sync(s,v,IntPtr.Zero,ref e));}
 // The tests have their own.
 public static Func<string,string> Reads=Read;public static Func<string,string,bool> Writes=Write;public static Action<string> Drops=Drop;

 // ---- What is kept in the setting: this word when the key is in the keyring, otherwise the key itself as Secret closes it.
 public const string Mark="keyring";
 public static bool Holds(string kept){return kept!=null && kept.Trim('"')==Mark;}
 // Only trusted once it can be read back.
 public static string Close(string name,string key){return Writes(name,key) && Reads(name)==key?Mark:Secret.Close(key);}
 // moved: what the setting becomes when a key from an earlier version went into the keyring just now. Otherwise null.
 public static string Open(string name,string kept,out string moved){
  moved=null;if(Holds(kept))return Reads(name);
  string key=Secret.Open(kept);if(!Os.Win && key!="" && Close(name,key)==Mark)moved=Mark;return key;
 }
 public static void Forget(string name,string kept){if(Holds(kept))Drops(name);}
}
}
