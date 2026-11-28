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

        if (argc > 67) { response_empty(); return 0; }
        PointerReadRequest request={0};
        request.finalJump=parseStringToSignedLong(argv[argc-1]);
        request.size=parseStringToInt(argv[1]);
        request.count=(size_t)argc-3;
        for(size_t i=0;i<request.count;i++) request.jumps[i]=parseStringToSignedLong(argv[i+2]);
        peekPointerBatch(&request,1,false);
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
        PointerReadRequest requests[40]={0};
        size_t item=0;
        int first=1;
        for(int i=1;i<=argc;i++) {
            if(i==argc || !strcmp(argv[i],"*")) {
                PointerReadRequest* r=&requests[item++];
                r->size=parseStringToInt(argv[first]);
                r->count=(size_t)(i-first-2);
                r->finalJump=parseStringToSignedLong(argv[i-1]);
                for(size_t j=0;j<r->count;j++) r->jumps[j]=parseStringToSignedLong(argv[first+1+j]);
                first=i+1;
            }
        }
        /* Legacy reads may observe mutable pointers. Keep independent chain
         * resolution; prefix reuse is available to an explicit future protocol. */
        peekPointerBatch(requests,item,false);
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
