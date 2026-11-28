// Keeps the notification that opened a closed app until the app asks for it.
//
// When a tap on a notification starts the app, iOS passes the notification in the scene's connection
// options. Unity's scene delegate (UnityScene) reads only links from those, and Firebase Messaging
// starts listening after launch, so the tap had no taker and the app opened on Home. This wraps
// UnityScene's connect method, stores the tap's string values as JSON and then lets Unity carry on.
// A tap on a running app still arrives through Firebase.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <UserNotifications/UserNotifications.h>
#import <objc/runtime.h>

static NSString *gHullaTappedPush = nil;
static NSObject *gHullaTappedPushLock = nil;

static void HullaKeepTap(NSDictionary *userInfo) {
    if (userInfo == nil) {
        return;
    }
    NSMutableDictionary *values = [NSMutableDictionary dictionary];
    for (id key in userInfo) {
        id value = userInfo[key];
        if ([key isKindOfClass:[NSString class]] && [value isKindOfClass:[NSString class]]) {
            values[key] = value;
        }
    }
    NSData *json = [NSJSONSerialization dataWithJSONObject:values options:0 error:nil];
    @synchronized(gHullaTappedPushLock) {
        gHullaTappedPush = json == nil ? nil : [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding];
    }
}

@interface HullaLaunchPush : NSObject
@end

@implementation HullaLaunchPush

+ (void)load {
    gHullaTappedPushLock = [[NSObject alloc] init];
    Class scene = NSClassFromString(@"UnityScene");
    SEL selector = @selector(scene:willConnectToSession:options:);
    Method method = scene == nil ? NULL : class_getInstanceMethod(scene, selector);
    if (method == NULL) {
        return;
    }
    typedef void (*Original)(id, SEL, UIScene *, UISceneSession *, UISceneConnectionOptions *);
    Original original = (Original)method_getImplementation(method);
    IMP replacement = imp_implementationWithBlock(^(id me, UIScene *connecting, UISceneSession *session, UISceneConnectionOptions *options) {
        HullaKeepTap(options.notificationResponse.notification.request.content.userInfo);
        original(me, selector, connecting, session, options);
    });
    method_setImplementation(method, replacement);
}

@end

extern "C" {

// The tapped notification's string values as a JSON object, once; null when there is none.
// The caller owns the returned string (Unity frees it).
const char *HullaTakeTappedPush(void) {
    NSString *taken = nil;
    @synchronized(gHullaTappedPushLock) {
        taken = gHullaTappedPush;
        gHullaTappedPush = nil;
    }
    return taken == nil ? NULL : strdup([taken UTF8String]);
}

}
