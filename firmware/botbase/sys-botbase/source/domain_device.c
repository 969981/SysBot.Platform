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

/* device command handlers; dispatch is owned by command_registry.def. */

int command_game(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;
        NsApplicationControlData* buf = (NsApplicationControlData*)malloc(sizeof(NsApplicationControlData));
        if (!buf) { response_empty(); return 0; }
        u64 outsize = getoutsize(buf);
        NacpLanguageEntry* langentry = NULL;
        if (outsize != 0) {
            if (!strcmp(argv[1], "icon")) {
                if (outsize < sizeof(buf->nacp) ||
                    outsize - sizeof(buf->nacp) > sizeof(buf->icon))
                {
                    response_empty();
                }
                else
                {
                    u64 iconSize = outsize - sizeof(buf->nacp);
                    response_bytes(buf->icon, iconSize, false);
                }
            }
            if (!strcmp(argv[1], "version"))
            {
                char version[0x11];
                memset(version, 0, sizeof(version));
                strncpy(version, buf->nacp.display_version, sizeof(version) - 1);

                response_text_fixed(version, sizeof(version));
            }
            if (!strcmp(argv[1], "rating"))
            {
                int rating = buf->nacp.rating_age[0];
                response_i32(rating);
            }
            if (!strcmp(argv[1], "author"))
            {
                char author[0x101];
                nacpGetLanguageEntry(&buf->nacp, &langentry);
                memset(author, 0, sizeof(author));
                if (!langentry) { free(buf); response_empty(); return 0; }
                strncpy(author, langentry->author, sizeof(author) - 1);

                response_text_fixed(author, sizeof(author));
            }
            if (!strcmp(argv[1], "name"))
            {
                char name[0x201];
                nacpGetLanguageEntry(&buf->nacp, &langentry);
                memset(name, 0, sizeof(name));
                if (!langentry) { free(buf); response_empty(); return 0; }
                strncpy(name, langentry->name, sizeof(name) - 1);

                response_text_fixed(name, sizeof(name));
            }
        }
        free(buf);
    return 0;
}

int command_getTitleID(int argc, char** argv)
{
    (void)argc; (void)argv;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

		response_hex64(meta.titleID);
    return 0;
}

int command_getTitleVersion(int argc, char** argv)
{
    (void)argc; (void)argv;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

		response_hex64(meta.titleVersion);
    return 0;
}

int command_getSystemLanguage(int argc, char** argv)
{
    (void)argc; (void)argv;

        //thanks zaksa
        setInitialize();
        u64 languageCode = 0;
        SetLanguage language = SetLanguage_ENUS;
        setGetSystemLanguage(&languageCode);
        setMakeLanguage(languageCode, &language);
        response_i32((int32_t)language);
    return 0;
}

int command_getMainNsoBase(int argc, char** argv)
{
    (void)argc; (void)argv;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

		response_hex64(meta.main_nso_base);
    return 0;
}

int command_getBuildID(int argc, char** argv)
{
    (void)argc; (void)argv;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

		response_bytes(meta.buildID, 8, true);
    return 0;
}

int command_getHeapBase(int argc, char** argv)
{
    (void)argc; (void)argv;

        MetaData meta = getMetaData();
        if (meta.main_nso_base == 0)
        {
            response_empty();
            return 0;
        }

		response_hex64(meta.heap_base);
    return 0;
}

int command_isProgramRunning(int argc, char** argv)
{
    (void)argc; (void)argv;

        if (argc != 2)
            return 0;
        u64 programId = parseStringToInt(argv[1]);
        bool isRunning = getIsProgramOpen(programId);
        response_bool(isRunning);
    return 0;
}

int command_getVersion(int argc, char** argv)
{
    (void)argc; (void)argv;

        response_text(VERSION_S);
    return 0;
}

int command_charge(int argc, char** argv)
{
    (void)argc; (void)argv;

        u32 charge;
        Result rc = psmInitialize();
        if (R_FAILED(rc))
            fatalThrow(rc);
        psmGetBatteryChargePercentage(&charge);

        response_u32(charge);
        psmExit();
    return 0;
}

int command_fdCount(int argc, char** argv)
{
    (void)argc; (void)argv;

        response_i32(fd_count);
    return 0;
}
