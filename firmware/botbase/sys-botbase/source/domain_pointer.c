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

/* pointer command handlers; dispatch is owned by command_registry.def. */

int command_pointer(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 2 || argc > 65)
            return 0;
		s64 jumps[argc - 1];
		for (int i = 1; i < argc; i++)
			jumps[i - 1] = parseStringToSignedLong(argv[i]);

		u64 solved = followMainPointer(jumps, argc - 1);
        response_hex64(solved);
    return 0;
}

int command_pointerAll(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 3 || argc > 66)
            return 0;
        s64 finalJump = parseStringToSignedLong(argv[argc - 1]);
        u64 count = argc - 2;
		s64 jumps[count];
		for (int i = 1; i < argc - 1; i++)
			jumps[i - 1] = parseStringToSignedLong(argv[i]);
		u64 solved = followMainPointer(jumps, count);
        if (solved != 0 && !botbase_add_offset(solved, finalJump, &solved)) solved = 0;

        response_hex64(solved);
    return 0;
}

int command_pointerRelative(int argc, char** argv)
{
    (void)argc; (void)argv;

		if(argc < 3)
            return 0;
        s64 finalJump = parseStringToSignedLong(argv[argc - 1]);
        u64 count = argc - 2;
        s64 jumps[count];
        for (int i = 1; i < argc - 1; i++)
            jumps[i - 1] = parseStringToSignedLong(argv[i]);
        u64 solved = followMainPointer(jumps, count);
        if (solved != 0)
        {
            if (!botbase_add_offset(solved, finalJump, &solved)) { response_empty(); return 0; }
            MetaData meta = getMetaData();
            if (meta.main_nso_base == 0)
            {
                response_empty();
                return 0;
            }
            if (solved < meta.heap_base) { response_empty(); return 0; }
            solved -= meta.heap_base;
        }

        response_hex64(solved);
    return 0;
}

int command_pointerPeek(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 4)
            return 0;
        if (BOTBASE_FAST_READS) {
            if(argc>67) { response_empty(); return 0; }
            LegacyPointerRead request={.size=parseStringToInt(argv[1]),.finalJump=parseStringToSignedLong(argv[argc-1]),.count=(size_t)argc-3};
            for(size_t i=0;i<request.count;++i) request.jumps[i]=parseStringToSignedLong(argv[i+2]);
            legacy_fast_pointer_batch(&request,1);
            return 0;
        }

        s64 finalJump = parseStringToSignedLong(argv[argc - 1]);
        u64 size = parseStringToInt(argv[1]);
        u64 count = argc - 3;
        s64 jumps[count];
        for (int i = 2; i < argc - 1; i++)
            jumps[i - 2] = parseStringToSignedLong(argv[i]);
        u64 solved = followMainPointer(jumps, count);
        if (!solved || !botbase_add_offset(solved, finalJump, &solved)) { response_empty(); return 0; }
        peek(solved, size);
    return 0;
}

int command_pointerPeekMulti(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 4)
            return 0;

        // Validate chain count and minimum argument shape before indexing arrays.
        int parts = 0, fields = 0;
        for (int i = 1; i <= argc; ++i) {
            if (i == argc || !strcmp(argv[i], "*")) {
                if (fields < 3 || fields > 66 || ++parts > 40) { response_empty(); return 0; }
                fields = 0;
            } else ++fields;
        }
        if (BOTBASE_FAST_READS) {
            LegacyPointerRead requests[40];
            size_t item=0, start=1;
            for(int i=1;i<=argc;++i) {
                if(i==argc || !strcmp(argv[i],"*")) {
                    LegacyPointerRead* request=&requests[item++];
                    request->size=parseStringToSignedLong(argv[start]);
                    request->finalJump=parseStringToSignedLong(argv[i-1]);
                    request->count=(size_t)i-start-2;
                    for(size_t j=0;j<request->count;++j) request->jumps[j]=parseStringToSignedLong(argv[start+j+1]);
                    start=(size_t)i+1;
                }
            }
            legacy_fast_pointer_batch(requests,item);
            return 0;
        }
        // legacy array capacity
        u64 offsets[40];
        u64 sizes[40];
        u64 itemCount = 0;

        u64 currIndex = 1;
        u64 lastIndex = 1;

        while (currIndex < argc)
        {
            // count first
            char* thisArg = argv[currIndex];
            while (strcmp(thisArg, "*"))
            {
                currIndex++;
                if (currIndex < argc)
                    thisArg = argv[currIndex];
                else
                    break;
            }

            u64 thisCount = currIndex - lastIndex;

            s64 finalJump = parseStringToSignedLong(argv[currIndex - 1]);
            u64 size = parseStringToSignedLong(argv[lastIndex]);
            u64 count = thisCount - 2;
            s64 jumps[count];
            for (int i = 1; i < count + 1; i++)
                jumps[i - 1] = parseStringToSignedLong(argv[i + lastIndex]);
            u64 solved = followMainPointer(jumps, count);
            if (!solved || !botbase_add_offset(solved, finalJump, &solved)) { response_empty(); return 0; }

            offsets[itemCount] = solved;
            sizes[itemCount] = size;
            itemCount++;
            currIndex++;
            lastIndex = currIndex;
        }

        peekMulti(offsets, sizes, itemCount);
    return 0;
}

int command_pointerPoke(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc < 4)
            return 0;

        s64 finalJump = parseStringToSignedLong(argv[argc - 1]);
        u64 count = argc - 3;
        s64 jumps[count];
        for (int i = 2; i < argc - 1; i++)
            jumps[i - 2] = parseStringToSignedLong(argv[i]);
        u64 solved = followMainPointer(jumps, count);
        if (!solved || !botbase_add_offset(solved, finalJump, &solved)) return 0;

        u64 size;
        u8* data = parseStringToByteBuffer(argv[1], &size);
        poke(solved, size, data);
        free(data);
    return 0;
}
