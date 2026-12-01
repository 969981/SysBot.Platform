#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "runtime.h"
#include "util.h"
#include "freeze.h"
#include "freeze_worker_ownership.h"
#include "ntp.h"
#include "transport.h"
#include "response.h"

/* freeze command handlers; dispatch is owned by command_registry.def. */

int command_freeze(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        if(!freeze_worker_legacy_mutation_begin())return 0;
        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            /* no ACK on legacy mutation failure */
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = 0;
        u8* data = parseStringToByteBuffer(argv[2], &size);
        if (!data || !size) { free(data); return 0; }
        addToFreezeMap(offset, data, size, meta.titleID);
    return 0;
}

int command_unFreeze(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;

        if(!freeze_worker_legacy_mutation_begin())return 0;
        u64 offset = parseStringToInt(argv[1]);
        removeFromFreezeMap(offset);
    return 0;
}

int command_freezeCount(int argc, char** argv)
{
    (void)argc; (void)argv;

        int count = getFreezeCount(false);
        response_freeze_count((uint32_t)count);
    return 0;
}

int command_freezeClear(int argc, char** argv)
{
    (void)argc; (void)argv;

        if(!freeze_worker_legacy_mutation_begin())return 0;
        clearFreezes();
        freeze_worker_clear_fault();
        freeze_worker_after_clear();
    return 0;
}

int command_freezePause(int argc, char** argv)
{
    (void)argc; (void)argv;
    if(freeze_worker_legacy_mutation_begin())freeze_worker_pause();
    return 0;
}

int command_freezeUnpause(int argc, char** argv)
{
    (void)argc; (void)argv;
    if(freeze_worker_legacy_mutation_begin())freeze_worker_resume();
    return 0;
}
