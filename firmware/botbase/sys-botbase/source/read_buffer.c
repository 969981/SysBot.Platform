#include "read_buffer.h"
#include "wire.h"
#include <stdint.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>
static uint8_t pool[READ_BUFFER_CAP];
static atomic_flag leased = ATOMIC_FLAG_INIT;
void* read_buffer_acquire(size_t size)
{
    if (!size || size > BOTBASE_RESPONSE_CAP) return NULL;
    if (size <= sizeof(pool) && !atomic_flag_test_and_set_explicit(&leased, memory_order_acquire)) return pool;
    return malloc(size);
}
void read_buffer_release(void* data, size_t size)
{
    if (!data) return;
    if (data == pool) {
        memset(pool, 0, size <= sizeof(pool) ? size : sizeof(pool));
        atomic_flag_clear_explicit(&leased, memory_order_release);
    } else free(data);
}
