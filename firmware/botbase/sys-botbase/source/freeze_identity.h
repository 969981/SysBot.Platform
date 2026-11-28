#ifndef BOTBASE_FREEZE_IDENTITY_H
#define BOTBASE_FREEZE_IDENTITY_H
#include "freeze_ownership.h"
/* Called under freezeMutex. No weak timestamp/PID fallback. A nonce is scoped
 * to a sysmodule lifetime, not necessarily a complete console boot. */
bool freeze_identity_generate(FreezeNonce* boot,uint64_t* incarnation);
#endif
