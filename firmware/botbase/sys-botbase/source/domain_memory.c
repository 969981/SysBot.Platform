#include <switch.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "runtime.h"
#include "util.h"
#include "freeze.h"
#include "ntp.h"
#include "transport.h"
#include "response.h"
#include "legacy_read_context.h"

/* memory command handlers; dispatch is owned by command_registry.def. */

int command_peek(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        if (BOTBASE_FAST_READS) {
            legacy_fast_peek(LEGACY_HEAP,parseStringToInt(argv[1]),parseStringToInt(argv[2]),true);
            return 0;
        }

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = parseStringToInt(argv[2]);
        peekInfinite(meta.heap_base + offset, size);
    return 0;
}

int command_peekMulti(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        if (BOTBASE_FAST_READS) {
            size_t count=(size_t)(argc-1)/2;
            u64 offsets[count],sizes[count];
            for(size_t i=0;i<count;++i) {
                offsets[i]=parseStringToInt(argv[2*i+1]);
                sizes[i]=parseStringToInt(argv[2*i+2]);
            }
            legacy_fast_multi(LEGACY_HEAP,offsets,sizes,count);
            return 0;
        }

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

        u64 itemCount = (argc - 1) / 2;
        u64 offsets[itemCount];
        u64 sizes[itemCount];

        for (int i = 0; i < itemCount; ++i)
        {
            offsets[i] = meta.heap_base + parseStringToInt(argv[(i * 2) + 1]);
            sizes[i] = parseStringToInt(argv[(i * 2) + 2]);
        }
        peekMulti(offsets, sizes, itemCount);
    return 0;
}

int command_peekAbsolute(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        if (BOTBASE_FAST_READS) {
            legacy_fast_peek(LEGACY_ABSOLUTE,parseStringToInt(argv[1]),parseStringToInt(argv[2]),true);
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = parseStringToInt(argv[2]);
        peekInfinite(offset, size);
    return 0;
}

int command_peekAbsoluteMulti(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        if (BOTBASE_FAST_READS) {
            size_t count=(size_t)(argc-1)/2;
            u64 offsets[count],sizes[count];
            for(size_t i=0;i<count;++i) {
                offsets[i]=parseStringToInt(argv[2*i+1]);
                sizes[i]=parseStringToInt(argv[2*i+2]);
            }
            legacy_fast_multi(LEGACY_ABSOLUTE,offsets,sizes,count);
            return 0;
        }

        u64 itemCount = (argc - 1) / 2;
        u64 offsets[itemCount];
        u64 sizes[itemCount];

        for (int i = 0; i < itemCount; ++i)
        {
            offsets[i] = parseStringToInt(argv[(i * 2) + 1]);
            sizes[i] = parseStringToInt(argv[(i * 2) + 2]);
        }
        peekMulti(offsets, sizes, itemCount);
    return 0;
}

int command_peekMain(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        if (BOTBASE_FAST_READS) {
            legacy_fast_peek(LEGACY_MAIN,parseStringToInt(argv[1]),parseStringToInt(argv[2]),true);
            return 0;
        }

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = parseStringToInt(argv[2]);
        peekInfinite(meta.main_nso_base + offset, size);
    return 0;
}

int command_peekMainMulti(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc % 2 == 0)
            return 0;

        if (BOTBASE_FAST_READS) {
            size_t count=(size_t)(argc-1)/2;
            u64 offsets[count],sizes[count];
            for(size_t i=0;i<count;++i) {
                offsets[i]=parseStringToInt(argv[2*i+1]);
                sizes[i]=parseStringToInt(argv[2*i+2]);
            }
            legacy_fast_multi(LEGACY_MAIN,offsets,sizes,count);
            return 0;
        }

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

        u64 itemCount = (argc - 1) / 2;
        u64 offsets[itemCount];
        u64 sizes[itemCount];

        for (int i = 0; i < itemCount; ++i)
        {
            offsets[i] = meta.main_nso_base + parseStringToInt(argv[(i * 2) + 1]);
            sizes[i] = parseStringToInt(argv[(i * 2) + 2]);
        }
        peekMulti(offsets, sizes, itemCount);
    return 0;
}

int command_poke(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            /* no ACK on legacy mutation failure */
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = 0;
        u8* data = parseStringToByteBuffer(argv[2], &size);
        poke(meta.heap_base + offset, size, data);
        free(data);
    return 0;
}

int command_pokeAbsolute(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        u64 offset = parseStringToInt(argv[1]);
        u64 size = 0;
        u8* data = parseStringToByteBuffer(argv[2], &size);
        poke(offset, size, data);
        free(data);
    return 0;
}

int command_pokeMain(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 3)
            return 0;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            /* no ACK on legacy mutation failure */
            return 0;
        }

        u64 offset = parseStringToInt(argv[1]);
        u64 size = 0;
        u8* data = parseStringToByteBuffer(argv[2], &size);
        poke(meta.main_nso_base + offset, size, data);
        free(data);
    return 0;
}
