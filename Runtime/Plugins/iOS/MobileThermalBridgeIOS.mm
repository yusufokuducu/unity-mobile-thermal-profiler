#if UNITY_IOS || __IOS__
#import <Foundation/Foundation.h>
#include <atomic>

static std::atomic<int> s_CachedIOSThermalState(0);
static bool s_NotificationRegistered = false;

extern "C" void YusufMobileThermal_RegisterNotifications()
{
    if (s_NotificationRegistered)
        return;

    s_NotificationRegistered = true;
    NSProcessInfo* info = [NSProcessInfo processInfo];
    if ([info respondsToSelector:@selector(thermalState)])
    {
        s_CachedIOSThermalState.store((int)[info thermalState], std::memory_order_relaxed);
        [[NSNotificationCenter defaultCenter]
            addObserverForName:NSProcessInfoThermalStateDidChangeNotification
                        object:nil
                         queue:nil
                    usingBlock:^(NSNotification* _Nonnull note) {
                        NSProcessInfo* proc = [NSProcessInfo processInfo];
                        s_CachedIOSThermalState.store((int)[proc thermalState], std::memory_order_relaxed);
                    }];
    }
}

extern "C" int YusufMobileThermal_GetIOSThermalState()
{
    if (!s_NotificationRegistered)
    {
        YusufMobileThermal_RegisterNotifications();
    }
    return s_CachedIOSThermalState.load(std::memory_order_relaxed);
}
#endif
