#include "performance_metrics.h"
#include <stddef.h>
#include <string.h>
#include "dispatcher.h"
#include "response.h"
#define BOTBASE_COMMAND(name, domain, reply) int command_##name(int argc, char** argv);
#include "command_registry.def"
#undef BOTBASE_COMMAND

typedef int (*CommandHandler)(int, char**);
typedef struct { const char* name; CommandHandler handler; int reply; } CommandEntry;
static const CommandEntry commands[] = {
#define BOTBASE_COMMAND(name, domain, reply) { #name, command_##name, reply },
#include "command_registry.def"
#undef BOTBASE_COMMAND
};

int argmain(int argc, char** argv)
{
    if (argc <= 0 || !argv || !argv[0]) return 0;
    for (size_t i = 0; i < sizeof(commands)/sizeof(commands[0]); ++i)
        if (strcmp(argv[0], commands[i].name) == 0)
        {
            bool measure = strcmp(argv[0], "getPerformanceMetrics") != 0;
            uint64_t start = measure ? perf_now() : 0;
            response_begin();
            int result = commands[i].handler(argc, argv);
            if (commands[i].reply && !response_emitted()) response_empty();
            if (measure) perf_record(PERF_DISPATCH, start, response_failed());
            return result;
        }
    return 0;
}
